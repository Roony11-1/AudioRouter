using AudioRouter.Core.Application.Interfaces;
using NAudio.CoreAudioApi;

namespace AudioRouter.Infrastructure.Windows.CoreAudio;

/// <summary>
/// Enrutado de salida por proceso. Windows no permite reasignar una sesión
/// existente a otro endpoint, así que el mecanismo es en vivo: se captura el
/// audio del proceso (process loopback) en su dispositivo actual, se atenúa su
/// sesión original a un volumen positivo ínfimo (inaudible, para que la
/// captura —que es post-volumen de sesión— siga recibiendo señal) y se
/// reproduce en el destino (<see cref="ProcessLoopbackRoutingEngine"/>).
/// Restaurar deshace el pipeline y devuelve su volumen original a la sesión.
/// </summary>
public sealed class WindowsAudioOutputRouter(MMDeviceEnumerator enumerator) : IAudioOutputRouter, IAudioVolumeController
{
    /// <summary>Una fuente capturada dentro de una ruta (un engine por dispositivo origen).</summary>
    private sealed class SourceRoute(
        string sourceDeviceId,
        ProcessLoopbackRoutingEngine engine,
        float originalVolume,
        bool isMuted,
        Action stoppedHandler)
    {
        public string SourceDeviceId { get; } = sourceDeviceId;
        public ProcessLoopbackRoutingEngine Engine { get; } = engine;
        public float OriginalVolume { get; set; } = originalVolume;
        public bool IsMuted { get; set; } = isMuted;
        public Action StoppedHandler { get; } = stoppedHandler;
    }

    /// <summary>
    /// Ruta de un proceso hacia un destino. Un proceso puede tener sesiones en
    /// varios dispositivos a la vez (p. ej. navegador con streams en auriculares
    /// y en altavoces del notebook): cada sesión fuera del destino es una
    /// fuente capturada; una sesión nativa ya en el destino no se toca.
    /// </summary>
    private sealed class ActiveRoute(string targetDeviceId, List<SourceRoute> sources)
    {
        public string TargetDeviceId { get; } = targetDeviceId;
        public List<SourceRoute> Sources { get; } = sources;

        public bool ContainsSource(string deviceId)
            => Sources.Any(s => s.SourceDeviceId == deviceId);
    }

    private readonly MMDeviceEnumerator _enumerator = enumerator;
    private readonly SemaphoreSlim _routeLock = new(1, 1);
    private readonly Lock _routesGate = new();
    private readonly Dictionary<int, ActiveRoute> _routes = [];
    private bool _disposed;

    public bool IsRouted(int processId)
    {
        lock (_routesGate)
        {
            return _routes.ContainsKey(processId);
        }
    }

    public async Task<RouteResult> RouteAsync(
        int processId,
        string targetOutputDeviceId,
        CancellationToken cancellationToken = default)
    {
        if (processId <= 0)
            return RouteResult.Fail("System sounds cannot be rerouted.");

        if (string.IsNullOrWhiteSpace(targetOutputDeviceId))
            return RouteResult.Fail("Select a target output device.");

        await _routeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_disposed) return RouteResult.Fail("Router is disposed.");

            // Re-enrutar: primero se retira la ruta anterior (si la hay).
            ActiveRoute? existing;
            lock (_routesGate)
            {
                _routes.TryGetValue(processId, out existing);
            }

            if (existing is not null)
            {
                if (existing.TargetDeviceId == targetOutputDeviceId)
                    return RouteResult.Ok(isLoopbackRoute: true);

                StopRoute(processId, existing);
            }

            var sessionDevices = FindDevicesWithProcess(processId);
            if (sessionDevices.Count == 0)
                return RouteResult.Fail("The process has no active output session.");

            // Fuentes a capturar: toda sesión del proceso fuera del destino.
            // Así, un proceso con sesiones en Auriculares + Realtek puede pasar
            // directo a Realtek (se captura Auriculares) sin un intermediario.
            // Una sesión nativa ya en el destino sigue sonando tal cual.
            var sourceDevices = new List<MMDevice>();
            foreach (var device in sessionDevices)
            {
                if (device.ID == targetOutputDeviceId)
                {
                    try { device.Dispose(); } catch { }
                }
                else
                {
                    sourceDevices.Add(device);
                }
            }

            if (sourceDevices.Count == 0)
                return RouteResult.Ok();

            var newSources = new List<SourceRoute>();

            void RollbackSources()
            {
                foreach (var source in newSources)
                {
                    source.Engine.StoppedUnexpectedly -= source.StoppedHandler;
                    try { source.Engine.Stop(); } catch { }
                    try { source.Engine.Dispose(); } catch { }
                    TryRestoreSessionVolume(source.SourceDeviceId, processId, source.OriginalVolume, source.IsMuted);
                }

                newSources.Clear();
            }

            void DisposeCandidatesFrom(int index)
            {
                for (var j = index; j < sourceDevices.Count; j++)
                {
                    try { sourceDevices[j].Dispose(); } catch { }
                }
            }

            for (var i = 0; i < sourceDevices.Count; i++)
            {
                var sourceDevice = sourceDevices[i];
                var sourceDeviceId = sourceDevice.ID;

                // Atenuar la sesión original antes de arrancar la captura: evita
                // cualquier ráfaga a volumen real en el destino mientras el motor
                // compensa la ganancia de captura (1 / scale).
                if (!TrySilenceSession(sourceDeviceId, processId, out var originalVolume, out var originalMuted))
                {
                    DisposeCandidatesFrom(i);
                    RollbackSources();
                    return RouteResult.Fail("Could not access the original audio session.");
                }

                // Instancia propia del destino por engine: cada engine dispone
                // los MMDevice que recibe al parar.
                var targetDevice = FindDevice(targetOutputDeviceId);
                if (targetDevice is null)
                {
                    TryRestoreSessionVolume(sourceDeviceId, processId, originalVolume, originalMuted);
                    DisposeCandidatesFrom(i);
                    RollbackSources();
                    return RouteResult.Fail("Target output device is not available.");
                }

                var engine = new ProcessLoopbackRoutingEngine(sourceDevice, targetDevice, processId);
                engine.SetMuted(originalMuted);
                Action stoppedHandler = () => OnEngineStopped(processId, engine);
                engine.StoppedUnexpectedly += stoppedHandler;

                try
                {
                    // El arranque de la captura puede colgarse en casos raros:
                    // se acota con un timeout para no dejar la UI en "routing…".
                    var startTask = engine.StartAsync(cancellationToken);
                    var winner = await Task.WhenAny(
                        startTask,
                        Task.Delay(TimeSpan.FromSeconds(10), cancellationToken)).ConfigureAwait(false);

                    if (!ReferenceEquals(winner, startTask))
                        throw new TimeoutException("Timed out starting audio capture for the process.");

                    await startTask.ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    engine.StoppedUnexpectedly -= stoppedHandler;
                    engine.Dispose();
                    TryRestoreSessionVolume(sourceDeviceId, processId, originalVolume, originalMuted);
                    DisposeCandidatesFrom(i + 1);
                    RollbackSources();
                    throw;
                }
                catch (Exception ex)
                {
                    engine.StoppedUnexpectedly -= stoppedHandler;
                    engine.Dispose();
                    TryRestoreSessionVolume(sourceDeviceId, processId, originalVolume, originalMuted);
                    DisposeCandidatesFrom(i + 1);
                    RollbackSources();
                    return RouteResult.Fail(ex.Message);
                }

                newSources.Add(new SourceRoute(sourceDeviceId, engine, originalVolume, originalMuted, stoppedHandler));
            }

            var route = new ActiveRoute(targetOutputDeviceId, newSources);
            lock (_routesGate)
            {
                _routes[processId] = route;
            }

            return RouteResult.Ok(isLoopbackRoute: true);
        }
        finally
        {
            _routeLock.Release();
        }
    }

    public async Task<RouteResult> RestoreAsync(int processId, CancellationToken cancellationToken = default)
    {
        await _routeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ActiveRoute? route;
            lock (_routesGate)
            {
                _routes.TryGetValue(processId, out route);
            }

            if (route is null) return RouteResult.Ok();

            StopRoute(processId, route);
            return RouteResult.Ok();
        }
        finally
        {
            _routeLock.Release();
        }
    }

    private void OnEngineStopped(int processId, ProcessLoopbackRoutingEngine engine)
    {
        // La captura de una fuente murió (p. ej. el proceso terminó): se retira
        // solo esa fuente y se devuelve su volumen original por si la sesión
        // sigue viva; las demás fuentes de la ruta continúan.
        _ = Task.Run(async () =>
        {
            await _routeLock.WaitAsync().ConfigureAwait(false);
            try
            {
                ActiveRoute? route;
                lock (_routesGate)
                {
                    if (!_routes.TryGetValue(processId, out route)) return;
                }

                var source = route.Sources.FirstOrDefault(s => ReferenceEquals(s.Engine, engine));
                if (source is null) return;

                route.Sources.Remove(source);
                if (route.Sources.Count == 0)
                {
                    lock (_routesGate)
                    {
                        if (_routes.TryGetValue(processId, out var current) && ReferenceEquals(current, route))
                            _routes.Remove(processId);
                    }
                }

                source.Engine.StoppedUnexpectedly -= source.StoppedHandler;
                try { source.Engine.Stop(); } catch { }
                try { source.Engine.Dispose(); } catch { }
                TryRestoreSessionVolume(source.SourceDeviceId, processId, source.OriginalVolume, source.IsMuted);
            }
            catch
            {
                // defensa
            }
            finally
            {
                _routeLock.Release();
            }
        });
    }

    private void StopRoute(int processId, ActiveRoute route)
    {
        lock (_routesGate)
        {
            if (_routes.TryGetValue(processId, out var current) && ReferenceEquals(current, route))
                _routes.Remove(processId);
        }

        foreach (var source in route.Sources)
        {
            source.Engine.StoppedUnexpectedly -= source.StoppedHandler;
            try { source.Engine.Stop(); } catch { }
            try { source.Engine.Dispose(); } catch { }

            TryRestoreSessionVolume(source.SourceDeviceId, processId, source.OriginalVolume, source.IsMuted);
        }
    }

    public float? GetOutputDeviceVolume(string outputDeviceId)
    {
        if (string.IsNullOrWhiteSpace(outputDeviceId)) return null;

        try
        {
            using var device = FindDevice(outputDeviceId);
            if (device is null) return null;

            return device.AudioEndpointVolume.MasterVolumeLevelScalar;
        }
        catch
        {
            return null;
        }
    }

    public bool SetOutputDeviceVolume(string outputDeviceId, float volume)
    {
        if (string.IsNullOrWhiteSpace(outputDeviceId)) return false;

        try
        {
            using var device = FindDevice(outputDeviceId);
            if (device is null) return false;

            device.AudioEndpointVolume.MasterVolumeLevelScalar = Math.Clamp(volume, 0f, 1f);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public bool? GetOutputDeviceMuted(string outputDeviceId)
    {
        if (string.IsNullOrWhiteSpace(outputDeviceId)) return null;

        try
        {
            using var device = FindDevice(outputDeviceId);
            if (device is null) return null;

            return device.AudioEndpointVolume.Mute;
        }
        catch
        {
            return null;
        }
    }

    public bool SetOutputDeviceMuted(string outputDeviceId, bool muted)
    {
        if (string.IsNullOrWhiteSpace(outputDeviceId)) return false;

        try
        {
            using var device = FindDevice(outputDeviceId);
            if (device is null) return false;

            device.AudioEndpointVolume.Mute = muted;
            return true;
        }
        catch
        {
            return false;
        }
    }

    public float? GetInputDeviceVolume(string inputDeviceId)
    {
        if (string.IsNullOrWhiteSpace(inputDeviceId)) return null;

        try
        {
            using var device = FindDevice(inputDeviceId, DataFlow.Capture);
            if (device is null) return null;

            return device.AudioEndpointVolume.MasterVolumeLevelScalar;
        }
        catch
        {
            return null;
        }
    }

    public bool SetInputDeviceVolume(string inputDeviceId, float volume)
    {
        if (string.IsNullOrWhiteSpace(inputDeviceId)) return false;

        try
        {
            using var device = FindDevice(inputDeviceId, DataFlow.Capture);
            if (device is null) return false;

            device.AudioEndpointVolume.MasterVolumeLevelScalar = Math.Clamp(volume, 0f, 1f);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public bool? GetInputDeviceMuted(string inputDeviceId)
    {
        if (string.IsNullOrWhiteSpace(inputDeviceId)) return null;

        try
        {
            using var device = FindDevice(inputDeviceId, DataFlow.Capture);
            if (device is null) return null;

            return device.AudioEndpointVolume.Mute;
        }
        catch
        {
            return null;
        }
    }

    public bool SetInputDeviceMuted(string inputDeviceId, bool muted)
    {
        if (string.IsNullOrWhiteSpace(inputDeviceId)) return false;

        try
        {
            using var device = FindDevice(inputDeviceId, DataFlow.Capture);
            if (device is null) return false;

            device.AudioEndpointVolume.Mute = muted;
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Cambia el volumen relativo de todas las sesiones del proceso. Si el
    /// proceso está enrutado, la sesión origen se mantiene atenuada con el
    /// factor del engine y se actualiza el volumen que se restaurará.
    /// </summary>
    public bool SetProcessVolume(int processId, float volume)
    {
        if (processId <= 0) return false;

        volume = Math.Clamp(volume, 0f, 1f);

        _routeLock.Wait();
        try
        {
            if (_disposed) return false;

            ActiveRoute? route;
            lock (_routesGate)
            {
                _routes.TryGetValue(processId, out route);
            }

            if (route is not null)
            {
                foreach (var source in route.Sources)
                    source.OriginalVolume = volume;
            }

            var changed = false;
            try
            {
                using var devices = _enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active);
                for (var i = 0; i < devices.Count; i++)
                {
                    MMDevice? device = null;
                    try { device = devices[i]; } catch { continue; }
                    if (device is null) continue;

                    try
                    {
                        var isRouteSource = route is not null && route.ContainsSource(device.ID);
                        var targetVolume = isRouteSource
                            ? volume * ProcessLoopbackRoutingEngine.SessionSilenceScale
                            : volume;

                        var sessions = device.AudioSessionManager.Sessions;
                        if (sessions is not null)
                        {
                            for (var s = 0; s < sessions.Count; s++)
                            {
                                using var control = sessions[s];
                                if (control is null) continue;
                                if (unchecked((int)control.GetProcessID) != processId) continue;
                                if (control.SimpleAudioVolume is not { } sessionVolume) continue;

                                sessionVolume.Volume = targetVolume;
                                changed = true;
                            }
                        }
                    }
                    catch
                    {
                        // se prueba el siguiente endpoint
                    }
                    finally
                    {
                        try { device.Dispose(); } catch { }
                    }
                }
            }
            catch
            {
                // defensa
            }

            return changed;
        }
        finally
        {
            _routeLock.Release();
        }
    }

    /// <summary>
    /// Silencia/restaura todas las sesiones del proceso. Si está enrutado, la
    /// sesión origen NO se mutea (detendría la captura de loopback): se silencia
    /// el puente hacia el destino y el estado deseado queda en la ruta para
    /// restaurarlo al deshacer el enrutado.
    /// </summary>
    public bool SetProcessMuted(int processId, bool muted)
    {
        if (processId <= 0) return false;

        _routeLock.Wait();
        try
        {
            if (_disposed) return false;

            ActiveRoute? route;
            lock (_routesGate)
            {
                _routes.TryGetValue(processId, out route);
            }

            if (route is not null)
            {
                foreach (var source in route.Sources)
                {
                    source.IsMuted = muted;
                    source.Engine.SetMuted(muted);
                }
            }

            var changed = false;
            try
            {
                using var devices = _enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active);
                for (var i = 0; i < devices.Count; i++)
                {
                    MMDevice? device = null;
                    try { device = devices[i]; } catch { continue; }
                    if (device is null) continue;

                    try
                    {
                        // Las sesiones origen de una ruta viva deben seguir sin
                        // mutear para que la captura reciba señal.
                        if (route is not null && route.ContainsSource(device.ID))
                            continue;

                        var sessions = device.AudioSessionManager.Sessions;
                        if (sessions is not null)
                        {
                            for (var s = 0; s < sessions.Count; s++)
                            {
                                using var control = sessions[s];
                                if (control is null) continue;
                                if (unchecked((int)control.GetProcessID) != processId) continue;
                                if (control.SimpleAudioVolume is not { } sessionVolume) continue;

                                sessionVolume.Mute = muted;
                                changed = true;
                            }
                        }
                    }
                    catch
                    {
                        // se prueba el siguiente endpoint
                    }
                    finally
                    {
                        try { device.Dispose(); } catch { }
                    }
                }
            }
            catch
            {
                // defensa
            }

            // Enrutado: el mute ya se aplicó en el bridge aunque no haya
            // sesiones no-origen que tocar.
            return changed || route is not null;
        }
        finally
        {
            _routeLock.Release();
        }
    }

    #region Device/session lookup

    private MMDevice? FindDevice(string deviceId, DataFlow flow = DataFlow.Render)
    {
        try
        {
            using var devices = _enumerator.EnumerateAudioEndPoints(flow, DeviceState.Active);
            for (var i = 0; i < devices.Count; i++)
            {
                MMDevice? device = null;
                try { device = devices[i]; } catch { continue; }
                if (device is null) continue;

                string? id = null;
                try { id = device.ID; } catch { }

                if (id == deviceId) return device;

                try { device.Dispose(); } catch { }
            }
        }
        catch
        {
            // defensa
        }

        return null;
    }

    /// <summary>
    /// Todos los endpoints activos con sesión del proceso (puede haber varios
    /// a la vez). Los dispositivos devueltos quedan a cargo del llamador.
    /// </summary>
    private List<MMDevice> FindDevicesWithProcess(int processId)
    {
        var result = new List<MMDevice>();
        try
        {
            using var devices = _enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active);
            for (var i = 0; i < devices.Count; i++)
            {
                MMDevice? device = null;
                try { device = devices[i]; } catch { continue; }
                if (device is null) continue;

                var found = false;
                try
                {
                    var sessions = device.AudioSessionManager.Sessions;
                    if (sessions is not null)
                    {
                        for (var s = 0; s < sessions.Count; s++)
                        {
                            using var control = sessions[s];
                            if (control is not null && unchecked((int)control.GetProcessID) == processId)
                            {
                                found = true;
                                break;
                            }
                        }
                    }
                }
                catch
                {
                    // se prueba el siguiente endpoint
                }

                if (found)
                    result.Add(device);
                else
                    try { device.Dispose(); } catch { }
            }
        }
        catch
        {
            // defensa: devolver lo encontrado hasta aquí
        }

        return result;
    }

    /// <summary>
    /// Guarda el volumen actual de la sesión del proceso en el dispositivo
    /// origen y lo reduce a <c>volumen * SessionSilenceScale</c>. Con Mute la
    /// captura de process loopback sería silencio; con este volumen positivo
    /// ínfimo el origen es inaudible y la captura conserva la señal.
    /// </summary>
    private bool TrySilenceSession(string deviceId, int processId, out float originalVolume, out bool originalMuted)
    {
        originalVolume = 0f;
        originalMuted = false;
        try
        {
            using var device = FindDevice(deviceId);
            if (device is null) return false;

            var sessions = device.AudioSessionManager.Sessions;
            if (sessions is null) return false;

            // Se atenúan TODAS las sesiones del proceso en este dispositivo
            // (puede haber varios streams); el volumen/mute guardados son los
            // de la primera, que es el que representa al proceso en la UI.
            var silenced = false;
            for (var s = 0; s < sessions.Count; s++)
            {
                using var control = sessions[s];
                if (control is null) continue;
                if (unchecked((int)control.GetProcessID) != processId) continue;
                if (control.SimpleAudioVolume is not { } volume) continue;

                if (!silenced)
                {
                    originalVolume = volume.Volume;
                    originalMuted = volume.Mute;
                }

                // Sin mute en origen: la captura es post-mute y quedaría en
                // silencio. El estado deseado vive en la ruta/bridge.
                if (volume.Mute) volume.Mute = false;
                volume.Volume = volume.Volume * ProcessLoopbackRoutingEngine.SessionSilenceScale;
                silenced = true;
            }

            return silenced;
        }
        catch
        {
            // defensa
        }

        return false;
    }

    private void TryRestoreSessionVolume(string deviceId, int processId, float originalVolume, bool muted = false)
    {
        try
        {
            using var device = FindDevice(deviceId);
            if (device is null) return;

            var sessions = device.AudioSessionManager.Sessions;
            if (sessions is null) return;

            for (var s = 0; s < sessions.Count; s++)
            {
                using var control = sessions[s];
                if (control is null) continue;
                if (unchecked((int)control.GetProcessID) != processId) continue;

                if (control.SimpleAudioVolume is { } volume)
                {
                    volume.Volume = originalVolume;
                    volume.Mute = muted;
                }
            }
        }
        catch
        {
            // defensa
        }
    }

    #endregion

    public void Dispose()
    {
        List<ActiveRoute> routes;
        lock (_routesGate)
        {
            if (_disposed) return;
            _disposed = true;
            routes = [.. _routes.Values];
            _routes.Clear();
        }

        foreach (var route in routes)
        {
            foreach (var source in route.Sources)
            {
                source.Engine.StoppedUnexpectedly -= source.StoppedHandler;
                try { source.Engine.Stop(); } catch { }
                try { source.Engine.Dispose(); } catch { }
                // El proceso puede seguir vivo tras cerrar la app: restaurar volumen.
                TryRestoreSessionVolume(source.SourceDeviceId, source.Engine.ProcessId, source.OriginalVolume, source.IsMuted);
            }
        }

        _routeLock.Dispose();
    }
}
