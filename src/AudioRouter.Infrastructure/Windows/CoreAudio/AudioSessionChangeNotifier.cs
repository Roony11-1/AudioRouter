using NAudio.CoreAudioApi;

namespace AudioRouter.Infrastructure.Windows.CoreAudio;

/// <summary>
/// Observa las sesiones de audio de todos los endpoints activos del
/// <see cref="DataFlow"/> indicado y notifica cualquier cambio (volumen,
/// estado, creación o desconexión) a través de <see cref="Changed"/>.
///
/// Cada sesión real se identifica con una clave compuesta
/// (endpoint, identificador de sesión, identificador de instancia), por lo que
/// sesiones simultáneas de la misma aplicación en distintos endpoints —o con
/// distinto identificador reutilizado— no colisionan y conservan sus eventos.
///
/// Los endpoints se re-sincronizan con el sistema ante cambios de dispositivo
/// (<see cref="QueueResync"/>): los endpoints que aparecen se registran, los que
/// desaparecen se retiran y las sesiones muertas se podan en cada pasada, aunque
/// no llegue <c>OnSessionDisconnected</c>.
/// </summary>
internal sealed class AudioSessionChangeNotifier : IDisposable
{
    private readonly MMDeviceEnumerator _enumerator;
    private readonly DataFlow _flow;

    // _gate protege _devices, _sessions, _disposed y la copia de Changed.
    // _syncGate serializa SyncActiveDevices y Dispose. Orden de adquisición:
    // siempre _syncGate -> _gate; nunca al contrario. Las llamadas COM y los
    // eventos se invocan fuera de _gate.
    private readonly Lock _gate = new();
    private readonly Lock _syncGate = new();
    private readonly Dictionary<string, DeviceEntry> _devices = new(StringComparer.Ordinal);
    private readonly Dictionary<SessionKey, Registration> _sessions = [];
    private bool _disposed;

    private int _resyncPending;
    private int _resyncWorkerActive;

    public event Action? Changed;

    public AudioSessionChangeNotifier(MMDeviceEnumerator enumerator, DataFlow flow)
    {
        _enumerator = enumerator;
        _flow = flow;
        SyncActiveDevices();
    }

    private readonly record struct SessionKey(
        string DeviceId,
        string SessionIdentifier,
        string SessionInstanceIdentifier);

    private sealed class DeviceEntry(string id, MMDevice device, AudioSessionManager manager)
    {
        public string Id { get; } = id;
        public MMDevice Device { get; } = device;
        public AudioSessionManager Manager { get; } = manager;
        public AudioSessionManager.SessionCreatedDelegate? CreatedHandler { get; set; }
    }

    private sealed class Registration(
        SessionKey key,
        AudioSessionControl control,
        AudioSessionEventsHandler handler,
        DeviceEntry owner,
        Action sessionEndedCallback)
    {
        public SessionKey Key { get; } = key;
        public AudioSessionControl Control { get; } = control;
        public AudioSessionEventsHandler Handler { get; } = handler;
        public DeviceEntry Owner { get; } = owner;
        public Action SessionEndedCallback { get; } = sessionEndedCallback;
    }

    #region Resync scheduling

    /// <summary>
    /// Encola (sin bloquear al llamante) una re-sincronización de endpoints
    /// activos. Llamadas repetidas mientras hay trabajo en curso se coalescen
    /// en una única pasada adicional.
    /// </summary>
    public void QueueResync()
    {
        if (IsDisposed()) return;

        Interlocked.Exchange(ref _resyncPending, 1);
        if (Interlocked.Exchange(ref _resyncWorkerActive, 1) == 0)
            QueueResyncLoop();
    }

    private void QueueResyncLoop()
    {
        ThreadPool.QueueUserWorkItem(_ => RunResyncLoop());
    }

    private void RunResyncLoop()
    {
        try
        {
            while (true)
            {
                Interlocked.Exchange(ref _resyncPending, 0);
                if (IsDisposed()) break;

                try
                {
                    SyncActiveDevices();
                }
                catch
                {
                    // SyncActiveDevices no debe lanzar; defensa adicional.
                }

                if (IsDisposed()) break;
                if (Volatile.Read(ref _resyncPending) == 0) break;
            }
        }
        finally
        {
            Interlocked.Exchange(ref _resyncWorkerActive, 0);

            // Cierra la ventana de carrera con QueueResync: si quedó una
            // petición pendiente y ningún worker activo, relanza el bucle.
            if (!IsDisposed()
                && Volatile.Read(ref _resyncPending) == 1
                && Interlocked.Exchange(ref _resyncWorkerActive, 1) == 0)
            {
                QueueResyncLoop();
            }
        }
    }

    #endregion

    #region Endpoint/session synchronization

    private void SyncActiveDevices()
    {
        lock (_syncGate)
        {
            try
            {
                SyncActiveDevicesCore();
            }
            catch
            {
                // Nunca propagar: ni en el constructor ni en el ThreadPool.
            }
        }
    }

    private void SyncActiveDevicesCore()
    {
        if (IsDisposed()) return;

        var discovered = new Dictionary<string, MMDevice>(StringComparer.Ordinal);
        try
        {
            using var collection = _enumerator.EnumerateAudioEndPoints(_flow, DeviceState.Active);
            for (var i = 0; i < collection.Count; i++)
            {
                MMDevice? device;
                try
                {
                    device = collection[i];
                }
                catch
                {
                    continue;
                }

                if (device is null) continue;

                string? id = null;
                try
                {
                    id = device.ID;
                }
                catch
                {
                    // se descarta abajo
                }

                if (string.IsNullOrEmpty(id) || discovered.ContainsKey(id))
                {
                    TryDispose(device);
                    continue;
                }

                discovered[id] = device;
            }
        }
        catch
        {
            foreach (var device in discovered.Values)
                TryDispose(device);
            return;
        }

        HashSet<string> existingIds;
        lock (_gate)
        {
            existingIds = new HashSet<string>(_devices.Keys, StringComparer.Ordinal);
        }

        var orphanDevices = new List<MMDevice>();
        var newEntries = new List<DeviceEntry>();

        foreach (var (id, device) in discovered)
        {
            if (existingIds.Contains(id))
            {
                // Wrapper duplicado del endpoint ya conocido: se libera sin
                // tocar el MMDevice registrado.
                orphanDevices.Add(device);
                continue;
            }

            AudioSessionManager? manager = null;
            try
            {
                manager = device.AudioSessionManager;
            }
            catch
            {
                // se descarta abajo
            }

            if (manager is null)
            {
                TryDispose(device);
                continue;
            }

            var entry = new DeviceEntry(id, device, manager);
            AudioSessionManager.SessionCreatedDelegate created =
                (_, control) => OnSessionCreated(entry, control);
            entry.CreatedHandler = created;

            try
            {
                manager.OnSessionCreated += created;
            }
            catch
            {
                TryDispose(device);
                continue;
            }

            newEntries.Add(entry);
        }

        var removedEntries = new List<DeviceEntry>();
        var removedRegistrations = new List<Registration>();

        lock (_gate)
        {
            foreach (var pair in _devices.ToArray())
            {
                if (!discovered.ContainsKey(pair.Key))
                {
                    _devices.Remove(pair.Key);
                    removedEntries.Add(pair.Value);
                }
            }

            if (removedEntries.Count > 0)
            {
                var removedSet = new HashSet<DeviceEntry>(removedEntries);
                foreach (var pair in _sessions.ToArray())
                {
                    if (removedSet.Contains(pair.Value.Owner))
                    {
                        _sessions.Remove(pair.Key);
                        removedRegistrations.Add(pair.Value);
                    }
                }
            }

            foreach (var entry in newEntries)
            {
                if (_devices.ContainsKey(entry.Id))
                {
                    removedEntries.Add(entry);
                }
                else
                {
                    _devices[entry.Id] = entry;
                }
            }
        }

        foreach (var device in orphanDevices)
            TryDispose(device);

        foreach (var registration in removedRegistrations)
            CleanupRegistration(registration);

        foreach (var entry in removedEntries)
            CleanupEntry(entry);

        List<DeviceEntry> activeEntries;
        lock (_gate)
        {
            activeEntries = [.. _devices.Values];
        }

        foreach (var entry in activeEntries)
            RegisterExistingSessions(entry);
    }

    private void RegisterExistingSessions(DeviceEntry entry)
    {
        SessionCollection? sessions;
        try
        {
            sessions = entry.Manager.Sessions;
        }
        catch
        {
            return;
        }

        if (sessions is null) return;

        int count;
        try
        {
            count = sessions.Count;
        }
        catch
        {
            return;
        }

        var seen = new HashSet<SessionKey>();

        for (var i = 0; i < count; i++)
        {
            AudioSessionControl? control;
            try
            {
                // Cada acceso crea un wrapper nuevo: TryRegister asume la
                // propiedad del control (lo conserva o lo dispone).
                control = sessions[i];
            }
            catch
            {
                continue;
            }

            if (control is null) continue;

            if (TryRegister(control, entry, out var key) && key.HasValue)
                seen.Add(key.Value);
        }

        // Poda: registros de este endpoint que ya no aparecen en la
        // enumeración (sesión terminada sin OnSessionDisconnected, etc.).
        var stale = new List<Registration>();
        lock (_gate)
        {
            foreach (var pair in _sessions.ToArray())
            {
                if (pair.Value.Owner == entry && !seen.Contains(pair.Key))
                {
                    _sessions.Remove(pair.Key);
                    stale.Add(pair.Value);
                }
            }
        }

        foreach (var registration in stale)
            CleanupRegistration(registration);
    }

    #endregion

    #region Registration

    /// <summary>
    /// Registra el handler en <paramref name="control"/> asumiendo la propiedad
    /// del control: o queda registrado en el diccionario, o se dispone aquí.
    /// Devuelve true si la clave corresponde a una sesión existente/registrada.
    /// </summary>
    private bool TryRegister(AudioSessionControl control, DeviceEntry owner, out SessionKey? key)
    {
        key = null;

        string? sessionId = null;
        string? instanceId = null;
        try
        {
            sessionId = control.GetSessionIdentifier;
        }
        catch
        {
            // se descarta abajo
        }

        try
        {
            instanceId = control.GetSessionInstanceIdentifier;
        }
        catch
        {
            // se descarta abajo
        }

        if (string.IsNullOrEmpty(sessionId) || string.IsNullOrEmpty(instanceId))
        {
            TryDispose(control);
            return false;
        }

        var sessionKey = new SessionKey(owner.Id, sessionId, instanceId);
        key = sessionKey;

        // Comprobación rápida: disposed, endpoint dado de baja o duplicado.
        var duplicate = false;
        var abort = false;
        lock (_gate)
        {
            if (_disposed
                || !_devices.TryGetValue(owner.Id, out var current)
                || !ReferenceEquals(current, owner))
            {
                abort = true;
            }
            else if (_sessions.ContainsKey(sessionKey))
            {
                duplicate = true;
            }
        }

        if (abort || duplicate)
        {
            TryDispose(control);
            return duplicate;
        }

        var handler = new AudioSessionEventsHandler();
        Action endedCallback = () => OnSessionEnded(sessionKey, handler);
        handler.Changed += OnHandlerChanged;
        handler.SessionEnded += endedCallback;

        var registration = new Registration(sessionKey, control, handler, owner, endedCallback);

        try
        {
            control.RegisterEventClient(handler);
        }
        catch
        {
            // Endpoint no activo / sesión ya terminada: liberar sin registrar.
            try { handler.Changed -= OnHandlerChanged; } catch { }
            try { handler.SessionEnded -= endedCallback; } catch { }
            TryDispose(control);
            try { handler.Detach(); } catch { }
            return false;
        }

        var abortPost = false;
        var duplicatePost = false;
        lock (_gate)
        {
            if (_disposed
                || !_devices.TryGetValue(owner.Id, out var current)
                || !ReferenceEquals(current, owner))
            {
                abortPost = true;
            }
            else if (_sessions.ContainsKey(sessionKey))
            {
                // Otro hilo (p. ej. OnSessionCreated) registró esta misma
                // sesión justo antes: se conserva aquella y la clave cuenta
                // como vista para que la poda del resync no la retire.
                duplicatePost = true;
            }
            else
            {
                _sessions[sessionKey] = registration;
            }
        }

        if (abortPost || duplicatePost)
        {
            CleanupRegistration(registration);
            return duplicatePost;
        }

        return true;
    }

    private void OnSessionCreated(DeviceEntry entry, AudioSessionControl? newSession)
    {
        try
        {
            if (newSession is not null)
                TryRegister(newSession, entry, out _);
        }
        catch
        {
            // defensa: nunca propagar al callback COM de NAudio
        }

        Raise();
    }

    private void OnHandlerChanged() => Raise();

    private void OnSessionEnded(SessionKey key, AudioSessionEventsHandler handler)
    {
        Registration? removed = null;
        lock (_gate)
        {
            if (_sessions.TryGetValue(key, out var registration)
                && ReferenceEquals(registration.Handler, handler))
            {
                _sessions.Remove(key);
                removed = registration;
            }
        }

        if (removed is null) return;

        var captured = removed;
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try
            {
                CleanupRegistration(captured);
            }
            catch
            {
                // defensa
            }
        });
    }

    #endregion

    #region Cleanup / dispose

    private void CleanupRegistration(Registration registration)
    {
        // Quien retira el registro del diccionario es quien lo limpia, una
        // única vez. Todo en try/catch: un control ya desconectado no debe
        // hacer lanzar Dispose.
        try { registration.Handler.Changed -= OnHandlerChanged; } catch { }
        try { registration.Handler.SessionEnded -= registration.SessionEndedCallback; } catch { }
        try { registration.Control.UnRegisterEventClient(registration.Handler); } catch { }
        TryDispose(registration.Control);
        try { registration.Handler.Detach(); } catch { }
    }

    private static void CleanupEntry(DeviceEntry entry)
    {
        try
        {
            if (entry.CreatedHandler is not null)
                entry.Manager.OnSessionCreated -= entry.CreatedHandler;
        }
        catch
        {
            // defensa
        }

        // Disponer el MMDevice dispone también su AudioSessionManager.
        TryDispose(entry.Device);
    }

    public void Dispose()
    {
        lock (_syncGate)
        {
            List<Registration> registrations;
            List<DeviceEntry> entries;

            lock (_gate)
            {
                if (_disposed) return;
                _disposed = true;
                registrations = [.. _sessions.Values];
                _sessions.Clear();
                entries = [.. _devices.Values];
                _devices.Clear();
            }

            foreach (var registration in registrations)
                CleanupRegistration(registration);

            foreach (var entry in entries)
                CleanupEntry(entry);
        }
    }

    #endregion

    private bool IsDisposed()
    {
        lock (_gate)
        {
            return _disposed;
        }
    }

    private void Raise()
    {
        Action? handler;
        lock (_gate)
        {
            if (_disposed) return;
            handler = Changed;
        }

        try
        {
            handler?.Invoke();
        }
        catch
        {
            // defensa: los suscriptores no deben propagar hacia COM/Rx aquí
        }
    }

    private static void TryDispose(IDisposable? disposable)
    {
        try
        {
            disposable?.Dispose();
        }
        catch
        {
            // defensa
        }
    }
}
