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
    private sealed class ActiveRoute(
        string sourceDeviceId,
        string targetDeviceId,
        ProcessLoopbackRoutingEngine engine,
        float originalVolume,
        Action stoppedHandler)
    {
        public string SourceDeviceId { get; } = sourceDeviceId;
        public string TargetDeviceId { get; } = targetDeviceId;
        public ProcessLoopbackRoutingEngine Engine { get; } = engine;
        public float OriginalVolume { get; set; } = originalVolume;
        public Action StoppedHandler { get; } = stoppedHandler;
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

            var sourceDevice = FindDeviceWithProcess(processId);
            if (sourceDevice is null)
                return RouteResult.Fail("The process has no active output session.");

            var sourceDeviceId = sourceDevice.ID;
            if (sourceDeviceId == targetOutputDeviceId)
            {
                sourceDevice.Dispose();
                return RouteResult.Ok();
            }

            var targetDevice = FindDevice(targetOutputDeviceId);
            if (targetDevice is null)
            {
                sourceDevice.Dispose();
                return RouteResult.Fail("Target output device is not available.");
            }
            var targetDeviceId = targetDevice.ID;

            // Atenuar la sesión original antes de arrancar la captura: evita
            // cualquier ráfaga a volumen real en el destino mientras el motor
            // compensa la ganancia de captura (1 / scale).
            if (!TrySilenceSession(sourceDeviceId, processId, out var originalVolume))
            {
                try { sourceDevice.Dispose(); } catch { }
                try { targetDevice.Dispose(); } catch { }
                return RouteResult.Fail("Could not access the original audio session.");
            }

            var engine = new ProcessLoopbackRoutingEngine(sourceDevice, targetDevice, processId);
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

                var route = new ActiveRoute(sourceDeviceId, targetDeviceId, engine, originalVolume, stoppedHandler);
                lock (_routesGate)
                {
                    _routes[processId] = route;
                }

                return RouteResult.Ok(isLoopbackRoute: true);
            }
            catch (OperationCanceledException)
            {
                engine.StoppedUnexpectedly -= stoppedHandler;
                engine.Dispose();
                TryRestoreSessionVolume(sourceDeviceId, processId, originalVolume);
                throw;
            }
            catch (Exception ex)
            {
                engine.StoppedUnexpectedly -= stoppedHandler;
                engine.Dispose();
                TryRestoreSessionVolume(sourceDeviceId, processId, originalVolume);
                return RouteResult.Fail(ex.Message);
            }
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
        // La captura murió (p. ej. el proceso terminó): retirar la ruta y
        // devolver el volumen original por si la sesión sigue viva.
        _ = Task.Run(async () =>
        {
            ActiveRoute? route;
            lock (_routesGate)
            {
                _routes.TryGetValue(processId, out route);
            }

            if (route is null || !ReferenceEquals(route.Engine, engine)) return;

            await _routeLock.WaitAsync().ConfigureAwait(false);
            try
            {
                StopRoute(processId, route);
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

        route.Engine.StoppedUnexpectedly -= route.StoppedHandler;
        try { route.Engine.Stop(); } catch { }
        try { route.Engine.Dispose(); } catch { }

        TryRestoreSessionVolume(route.SourceDeviceId, processId, route.OriginalVolume);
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
                route.OriginalVolume = volume;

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
                        var isRouteSource = route is not null && device.ID == route.SourceDeviceId;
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

    private MMDevice? FindDeviceWithProcess(int processId)
    {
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

                if (found) return device;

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
    /// Guarda el volumen actual de la sesión del proceso en el dispositivo
    /// origen y lo reduce a <c>volumen * SessionSilenceScale</c>. Con Mute la
    /// captura de process loopback sería silencio; con este volumen positivo
    /// ínfimo el origen es inaudible y la captura conserva la señal.
    /// </summary>
    private bool TrySilenceSession(string deviceId, int processId, out float originalVolume)
    {
        originalVolume = 0f;
        try
        {
            using var device = FindDevice(deviceId);
            if (device is null) return false;

            var sessions = device.AudioSessionManager.Sessions;
            if (sessions is null) return false;

            for (var s = 0; s < sessions.Count; s++)
            {
                using var control = sessions[s];
                if (control is null) continue;
                if (unchecked((int)control.GetProcessID) != processId) continue;
                if (control.SimpleAudioVolume is not { } volume) return false;

                originalVolume = volume.Volume;
                volume.Volume = originalVolume * ProcessLoopbackRoutingEngine.SessionSilenceScale;
                return true;
            }
        }
        catch
        {
            // defensa
        }

        return false;
    }

    private void TryRestoreSessionVolume(string deviceId, int processId, float originalVolume)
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
                    return;
                }

                return;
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
            route.Engine.StoppedUnexpectedly -= route.StoppedHandler;
            try { route.Engine.Stop(); } catch { }
            try { route.Engine.Dispose(); } catch { }
            // El proceso puede seguir vivo tras cerrar la app: restaurar volumen.
            TryRestoreSessionVolume(route.SourceDeviceId, route.Engine.ProcessId, route.OriginalVolume);
        }

        _routeLock.Dispose();
    }
}
