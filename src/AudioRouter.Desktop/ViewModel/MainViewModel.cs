using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Reactive.Linq;
using AudioRouter.Core.Application.Interfaces;
using AudioRouter.Core.Application.UseCases;
using AudioRouter.Core.Domain.Models;

namespace AudioRouter.Desktop.ViewModel;

public sealed class MainViewModel : ViewModelBase, IDisposable
{
    private readonly IDisposable _outputSubscription;
    private readonly IDisposable _inputSubscription;
    private readonly RouteProcessOutput? _routeOutput;
    private readonly IAudioVolumeController? _volumeController;

    // Ruta deseada por proceso (overlay optimista): con loopback en vivo la
    // sesión sigue enumerada en su dispositivo original (con volumen ínfimo),
    // así que se muestran el destino y el volumen previos al enrutado.
    private readonly Dictionary<string, (string Id, string Name, float Volume, bool IsMuted)> _desiredRoutes = new(StringComparer.Ordinal);

    private ProcessItemViewModel? _selectedProcess;
    private ProcessItemViewModel? _draggingProcess;
    private OutputDeviceItemViewModel? _dropTargetOutput;
    private string? _routeStatusMessage;

    public ObservableCollection<InputDeviceItemViewModel> InputDevices { get; } = [];

    /// <summary>Entradas desconectadas/deshabilitadas, agrupadas aparte.</summary>
    public ObservableCollection<InputDeviceItemViewModel> UnavailableInputDevices { get; } = [];

    public ObservableCollection<OutputDeviceItemViewModel> OutputDevices { get; } = [];

    /// <summary>Salidas desconectadas/deshabilitadas, agrupadas aparte.</summary>
    public ObservableCollection<OutputDeviceItemViewModel> UnavailableOutputDevices { get; } = [];

    /// <summary>Nodos centrales del grafo, derivados de las sesiones de ambos lados.</summary>
    public ObservableCollection<ProcessItemViewModel> Processes { get; } = [];

    /// <summary>Procesos inactivos/expirados, agrupados aparte de los activos.</summary>
    public ObservableCollection<ProcessItemViewModel> InactiveProcesses { get; } = [];

    /// <summary>Líneas entrada→proceso y proceso→salida que dibuja la vista.</summary>
    public ObservableCollection<RoutingConnection> Connections { get; } = [];

    public MainViewModel(
        GetOutputDevices getOutputDevices,
        GetInputDevices getInputDevices,
        RouteProcessOutput? routeOutput = null,
        IAudioVolumeController? volumeController = null)
    {
        _routeOutput = routeOutput;
        _volumeController = volumeController;

        _outputSubscription = getOutputDevices
            .Execute()
            .ObserveOnDispatcher()
            .Subscribe(ReplaceOutputDevices, ex => Debug.WriteLine(ex));

        _inputSubscription = getInputDevices
            .Execute()
            .ObserveOnDispatcher()
            .Subscribe(ReplaceInputDevices, ex => Debug.WriteLine(ex));
    }

    /// <summary>Proceso seleccionado: solo sus líneas se dibujan en la vista.</summary>
    public ProcessItemViewModel? SelectedProcess
    {
        get => _selectedProcess;
        set
        {
            if (ReferenceEquals(_selectedProcess, value)) return;
            if (_selectedProcess is not null) _selectedProcess.IsSelected = false;
            _selectedProcess = value;
            if (value is not null) value.IsSelected = true;
            OnPropertyChanged(nameof(SelectedProcess));
        }
    }

    /// <summary>Proceso en arrastre ahora mismo (o null).</summary>
    public ProcessItemViewModel? DraggingProcess
    {
        get => _draggingProcess;
        set
        {
            if (SetProperty(ref _draggingProcess, value))
                OnPropertyChanged(nameof(IsDragging));
        }
    }

    public bool IsDragging => _draggingProcess is not null;

    /// <summary>Salida bajo el cursor durante el arrastre (o null).</summary>
    public OutputDeviceItemViewModel? DropTargetOutput
    {
        get => _dropTargetOutput;
        set
        {
            if (ReferenceEquals(_dropTargetOutput, value)) return;
            if (_dropTargetOutput is not null) _dropTargetOutput.IsDropTarget = false;
            _dropTargetOutput = value;
            if (value is not null) value.IsDropTarget = true;
            OnPropertyChanged(nameof(DropTargetOutput));
        }
    }

    /// <summary>
    /// Si una entrada es el lado de captura de un cable virtual
    /// ("CABLE Output" de VB-CABLE), devuelve su lado de reproducción
    /// emparejado ("CABLE Input"). Enrutando un proceso a ese endpoint de
    /// reproducción, el lado de captura suena como micrófono en las apps que
    /// lo seleccionen (p. ej. el "micrófono" de Discord percibe el audio).
    /// </summary>
    public OutputDeviceItemViewModel? FindVirtualMicPlayback(string captureFriendlyName)
    {
        var playbackName = VirtualMicPlaybackName(captureFriendlyName);
        if (playbackName is null) return null;

        return OutputDevices.FirstOrDefault(d =>
            string.Equals(d.FriendlyName, playbackName, StringComparison.OrdinalIgnoreCase));
    }

    private static string? VirtualMicPlaybackName(string captureFriendlyName)
    {
        const string outputSuffix = " Output";
        if (!captureFriendlyName.EndsWith(outputSuffix, StringComparison.OrdinalIgnoreCase))
            return null;

        var baseName = captureFriendlyName[..^outputSuffix.Length];
        return baseName + " Input";
    }

    private static bool IsVirtualMicPair(string captureFriendlyName, string playbackFriendlyName)
        => string.Equals(VirtualMicPlaybackName(captureFriendlyName), playbackFriendlyName, StringComparison.OrdinalIgnoreCase);

    public string? RouteStatusMessage
    {
        get => _routeStatusMessage;
        internal set
        {
            if (SetProperty(ref _routeStatusMessage, value))
                OnPropertyChanged(nameof(HasRouteStatus));
        }
    }

    public bool HasRouteStatus => !string.IsNullOrWhiteSpace(_routeStatusMessage);

    /// <summary>
    /// Enruta el proceso al dispositivo de salida destino (drag &amp; drop).
    /// Actualización optimista con overlay; si falla, se revierte.
    /// </summary>
    public async void AssignOutput(ProcessItemViewModel process, OutputDeviceItemViewModel target)
    {
        if (process is null || target is null || !target.IsAvailable) return;

        if (!process.CanRoute)
        {
            RouteStatusMessage = $"Only available, non-system processes can be rerouted.";
            return;
        }

        // Solo es no-op si el proceso suena ÚNICAMENTE en el destino. Si tiene
        // sesiones en varios dispositivos (p. ej. auriculares + altavoces del
        // notebook), soltarlo en uno de ellos debe mover las demás sesiones:
        // bloquear solo porque "ya tiene una sesión ahí" obligaba a pasar por
        // un intermediario para poder moverlo.
        var alreadyThere = !_desiredRoutes.ContainsKey(process.Key)
            && process.ActualOutputDeviceIds.Count > 0
            && process.ActualOutputDeviceIds.All(id => id == target.Id);
        if (alreadyThere)
        {
            RouteStatusMessage = $"{process.ProcessName} is already playing on {target.FriendlyName}.";
            return;
        }

        _desiredRoutes[process.Key] = (target.Id, target.FriendlyName, process.Volume, process.IsMuted);
        process.IsRouting = true;
        process.RoutingTargetName = target.FriendlyName;
        RouteStatusMessage = $"Routing {process.ProcessName} → {target.FriendlyName}…";
        RebuildGraph();

        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var result = _routeOutput is null
                ? RouteResult.Fail("Routing is not available.")
                : await _routeOutput.ExecuteAsync(process.ProcessId, target.Id, timeout.Token).ConfigureAwait(true);

            if (result.Success)
            {
                // Ruta nativa (sin loopback): el sonido quedó en el destino por
                // sí solo y el overlay sobra. Con loopback vivo el overlay se
                // conserva aunque ya existiera una sesión nativa en el destino:
                // las demás sesiones se reproducen ahí vía el puente.
                if (!result.IsLoopbackRoute)
                    _desiredRoutes.Remove(process.Key);

                var virtualCapture = InputDevices.FirstOrDefault(d => IsVirtualMicPair(d.FriendlyName, target.FriendlyName));
                RouteStatusMessage =
                    virtualCapture is not null && result.IsLoopbackRoute
                        ? $"{process.ProcessName} now plays into virtual microphone '{virtualCapture.FriendlyName}' (live route)."
                        : result.IsLoopbackRoute
                            ? $"{process.ProcessName} now plays on {target.FriendlyName} (live route)."
                            : $"{process.ProcessName} now plays on {target.FriendlyName}.";
            }
            else
            {
                _desiredRoutes.Remove(process.Key);
                RouteStatusMessage = $"Could not route {process.ProcessName}: {result.ErrorMessage}";
            }
        }
        catch (Exception ex)
        {
            _desiredRoutes.Remove(process.Key);
            RouteStatusMessage = $"Could not route {process.ProcessName}: {ex.Message}";
        }
        finally
        {
            process.IsRouting = false;
            process.RoutingTargetName = null;
            RebuildGraph();
        }
    }

    private void ReplaceOutputDevices(IReadOnlyList<AudioOutputDevice> devices)
    {
        var normalized = NormalizeDevices(devices,
            static (id, name, state, sessions) => new AudioOutputDevice(id, name, state, sessions));

        var active = normalized.Where(static d => d.State.IsAvaliable).ToList();
        var unavailable = normalized.Where(static d => !d.State.IsAvaliable).ToList();

        ReconcileCollection(
            OutputDevices,
            active,
            static device => device.Id,
            static item => item.Id,
            UpdateOutputDevice,
            device => new OutputDeviceItemViewModel(
                device,
                OnOutputDeviceVolumeChanged,
                _volumeController?.GetOutputDeviceVolume(device.Id),
                OnOutputDeviceMutedChanged,
                _volumeController?.GetOutputDeviceMuted(device.Id)));

        ReconcileCollection(
            UnavailableOutputDevices,
            unavailable,
            static device => device.Id,
            static item => item.Id,
            static (item, device) => item.Update(device),
            static device => new OutputDeviceItemViewModel(device));

        RebuildGraph();
    }

    private void ReplaceInputDevices(IReadOnlyList<AudioInputDevice> devices)
    {
        var normalized = NormalizeDevices(devices,
            static (id, name, state, sessions) => new AudioInputDevice(id, name, state, sessions));

        var active = normalized.Where(static d => d.State.IsAvaliable).ToList();
        var unavailable = normalized.Where(static d => !d.State.IsAvaliable).ToList();

        ReconcileCollection(
            InputDevices,
            active,
            static device => device.Id,
            static item => item.Id,
            UpdateInputDevice,
            device => new InputDeviceItemViewModel(
                device,
                OnInputDeviceVolumeChanged,
                _volumeController?.GetInputDeviceVolume(device.Id),
                OnInputDeviceMutedChanged,
                _volumeController?.GetInputDeviceMuted(device.Id)));

        ReconcileCollection(
            UnavailableInputDevices,
            unavailable,
            static device => device.Id,
            static item => item.Id,
            static (item, device) => item.Update(device),
            static device => new InputDeviceItemViewModel(device));

        RebuildGraph();
    }

    private void UpdateInputDevice(InputDeviceItemViewModel item, AudioInputDevice device)
    {
        var wasAvailable = item.IsAvailable;
        item.Update(device);

        if (device.State.IsAvaliable && (!wasAvailable || !item.HasVolume))
        {
            var volume = _volumeController?.GetInputDeviceVolume(device.Id);
            if (volume is not null)
                item.SetVolumeFromSource(volume.Value);
        }

        if (device.State.IsAvaliable && (!wasAvailable || !item.HasMute))
        {
            var muted = _volumeController?.GetInputDeviceMuted(device.Id);
            if (muted is not null)
                item.SetMuteFromSource(muted.Value);
        }
    }

    private void UpdateOutputDevice(OutputDeviceItemViewModel item, AudioOutputDevice device)
    {
        var wasAvailable = item.IsAvailable;
        item.Update(device);

        if (device.State.IsAvaliable && (!wasAvailable || !item.HasVolume))
        {
            var volume = _volumeController?.GetOutputDeviceVolume(device.Id);
            if (volume is not null)
                item.SetVolumeFromSource(volume.Value);
        }

        if (device.State.IsAvaliable && (!wasAvailable || !item.HasMute))
        {
            var muted = _volumeController?.GetOutputDeviceMuted(device.Id);
            if (muted is not null)
                item.SetMuteFromSource(muted.Value);
        }
    }

    private void OnProcessVolumeChanged(ProcessItemViewModel process, float volume)
    {
        // Mantener sincronizado el overlay para que el snapshot (que trae el
        // volumen atenuado de la sesión origen) no devuelva la barra a 0 %.
        if (_desiredRoutes.TryGetValue(process.Key, out var desired))
            _desiredRoutes[process.Key] = (desired.Id, desired.Name, volume, desired.IsMuted);

        _volumeController?.SetProcessVolume(process.ProcessId, volume);
    }

    private void OnProcessMutedChanged(ProcessItemViewModel process, bool muted)
    {
        // Igual que el volumen: en ruta, el snapshot trae la sesión origen sin
        // mutear (la captura necesita señal); el overlay conserva el deseado.
        if (_desiredRoutes.TryGetValue(process.Key, out var desired))
            _desiredRoutes[process.Key] = (desired.Id, desired.Name, desired.Volume, muted);

        _volumeController?.SetProcessMuted(process.ProcessId, muted);
    }

    private void OnOutputDeviceVolumeChanged(string deviceId, float volume)
        => _volumeController?.SetOutputDeviceVolume(deviceId, volume);

    private void OnOutputDeviceMutedChanged(string deviceId, bool muted)
        => _volumeController?.SetOutputDeviceMuted(deviceId, muted);

    private void OnInputDeviceVolumeChanged(string deviceId, float volume)
        => _volumeController?.SetInputDeviceVolume(deviceId, volume);

    private void OnInputDeviceMutedChanged(string deviceId, bool muted)
        => _volumeController?.SetInputDeviceMuted(deviceId, muted);

    #region Graph derivation

    private sealed class ProcessAccumulator(int processId, string processName, bool isSystem)
    {
        public int ProcessId { get; } = processId;
        public string ProcessName { get; } = processName;
        public bool IsSystem { get; } = isSystem;
        public string Key => $"{ProcessId}|{(IsSystem ? 1 : 0)}|{ProcessName}";

        public AudioSession? Representative { get; set; }

        public Dictionary<string, ProcessItemViewModel.SessionOnDevice> InputSessionsByDevice { get; } =
            new(StringComparer.Ordinal);

        public Dictionary<string, ProcessItemViewModel.SessionOnDevice> OutputSessionsByDevice { get; } =
            new(StringComparer.Ordinal);

        public IReadOnlyList<string> ActualOutputIds { get; set; } = [];
    }

    private sealed record ConnectionData(
        string Key,
        RoutingConnectionKind Kind,
        object SourceItem,
        object TargetItem,
        string ProcessKey,
        string DeviceId,
        bool IsActive);

    /// <summary>
    /// Recalcula procesos y conexiones desde las sesiones actuales de las
    /// columnas de entrada y salida. Las sesiones de un mismo proceso en
    /// distintos dispositivos producen un único nodo central con una línea por
    /// dispositivo asociado.
    /// </summary>
    private void RebuildGraph()
    {
        var accumulators = new Dictionary<string, ProcessAccumulator>(StringComparer.Ordinal);

        ProcessAccumulator GetAccumulator(AudioSession session)
        {
            var key = $"{session.ProcessId}|{(session.IsSystem ? 1 : 0)}|{session.ProcessName}";
            if (!accumulators.TryGetValue(key, out var acc))
            {
                acc = new ProcessAccumulator(session.ProcessId, session.ProcessName, session.IsSystem);
                accumulators[key] = acc;
            }

            if (acc.Representative is null
                || SessionStateRank(session.State) < SessionStateRank(acc.Representative.State))
            {
                acc.Representative = session;
            }

            return acc;
        }

        foreach (var device in InputDevices)
        {
            foreach (var session in device.Sessions)
            {
                // La reproducción del propio engine de rutas no es un proceso
                // más a mostrar (es nuestro pipeline de loopback).
                if (session is null || session.ProcessId == Environment.ProcessId) continue;
                var acc = GetAccumulator(session);
                acc.InputSessionsByDevice[device.Id] =
                    new ProcessItemViewModel.SessionOnDevice(
                        device.Id, device.FriendlyName, session.State, session.Volume, IsOutput: false);
            }
        }

        foreach (var device in OutputDevices)
        {
            foreach (var session in device.Sessions)
            {
                if (session is null || session.ProcessId == Environment.ProcessId) continue;
                var acc = GetAccumulator(session);
                acc.OutputSessionsByDevice[device.Id] =
                    new ProcessItemViewModel.SessionOnDevice(
                        device.Id, device.FriendlyName, session.State, session.Volume, IsOutput: true);
            }
        }

        // Rutas deseadas de procesos que ya no existen: se descartan.
        foreach (var key in _desiredRoutes.Keys.ToArray())
        {
            if (!accumulators.ContainsKey(key))
                _desiredRoutes.Remove(key);
        }

        foreach (var acc in accumulators.Values)
        {
            acc.ActualOutputIds = [.. acc.OutputSessionsByDevice.Keys];

            if (_desiredRoutes.TryGetValue(acc.Key, out var desired) && acc.Representative is not null)
            {
                // La sesión real está atenuada al mínimo por el engine; la UI
                // conserva el volumen que el usuario tenía antes de enrutar.
                acc.Representative = new AudioSession(
                    acc.Representative.ProcessName,
                    acc.Representative.ProcessId,
                    acc.Representative.State,
                    desired.Volume,
                    acc.Representative.IsSystem,
                    desired.IsMuted);

                acc.OutputSessionsByDevice.Clear();
                acc.OutputSessionsByDevice[desired.Id] = new ProcessItemViewModel.SessionOnDevice(
                    desired.Id, desired.Name, acc.Representative.State, desired.Volume, IsOutput: true);
            }
        }

        // Los activos siempre van arriba y ordenados por nombre; los inactivos
        // o expirados se agrupan aparte para que no hagan ruido en la lista.
        var ordered = accumulators.Values
            .OrderBy(acc => acc.ProcessName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(acc => acc.ProcessId)
            .ToList();

        var activeAccs = ordered
            .Where(static acc => acc.Representative?.State.IsAvaliable == true)
            .ToList();
        var inactiveAccs = ordered
            .Where(static acc => acc.Representative?.State.IsAvaliable != true)
            .ToList();

        void ApplyProcess(ProcessItemViewModel item, ProcessAccumulator acc)
            => item.Update(
                acc.Representative!,
                [.. acc.InputSessionsByDevice.Keys],
                [.. acc.OutputSessionsByDevice.Keys],
                [.. acc.InputSessionsByDevice.Values],
                [.. acc.OutputSessionsByDevice.Values],
                acc.ActualOutputIds);

        ReconcileCollection(
            Processes,
            activeAccs,
            static acc => acc.Key,
            static item => item.Key,
            ApplyProcess,
            acc => new ProcessItemViewModel(acc.ProcessId, acc.ProcessName, acc.IsSystem, OnProcessVolumeChanged, OnProcessMutedChanged));

        ReconcileCollection(
            InactiveProcesses,
            inactiveAccs,
            static acc => acc.Key,
            static item => item.Key,
            ApplyProcess,
            acc => new ProcessItemViewModel(acc.ProcessId, acc.ProcessName, acc.IsSystem, OnProcessVolumeChanged, OnProcessMutedChanged));

        var inputById = InputDevices.ToDictionary(item => item.Id, StringComparer.Ordinal);
        var outputById = OutputDevices.ToDictionary(item => item.Id, StringComparer.Ordinal);
        var processByKey = Processes.ToDictionary(item => item.Key, StringComparer.Ordinal);
        foreach (var item in InactiveProcesses)
            processByKey[item.Key] = item;

        var connectionData = new List<ConnectionData>();

        // Se incluyen también los procesos agrupados (inactivos/expirados) para
        // que al seleccionarlos se dibujen sus líneas desde/hacia los dispositivos.
        foreach (var acc in activeAccs.Concat(inactiveAccs))
        {
            if (!processByKey.TryGetValue(acc.Key, out var process)) continue;

            foreach (var (deviceId, sessionOnDevice) in acc.InputSessionsByDevice)
            {
                if (!inputById.TryGetValue(deviceId, out var input)) continue;
                connectionData.Add(new ConnectionData(
                    $"in|{deviceId}|{acc.Key}",
                    RoutingConnectionKind.InputToProcess,
                    input,
                    process,
                    acc.Key,
                    deviceId,
                    sessionOnDevice.State is AudioSessionState.Active));
            }

            foreach (var (deviceId, sessionOnDevice) in acc.OutputSessionsByDevice)
            {
                if (!outputById.TryGetValue(deviceId, out var output)) continue;
                connectionData.Add(new ConnectionData(
                    $"out|{acc.Key}|{deviceId}",
                    RoutingConnectionKind.ProcessToOutput,
                    process,
                    output,
                    acc.Key,
                    deviceId,
                    sessionOnDevice.State is AudioSessionState.Active));
            }
        }

        ReconcileCollection(
            Connections,
            connectionData,
            static data => data.Key,
            static item => item.Key,
            static (item, data) => item.UpdateEndpoints(data.SourceItem, data.TargetItem, data.IsActive),
            static data => new RoutingConnection(
                data.Kind, data.Key, data.SourceItem, data.TargetItem, data.ProcessKey, data.DeviceId, data.IsActive));

        // Si la sesión seleccionada desapareció (o el proceso se movió entre
        // la lista activa y la agrupada, que crea otra instancia), se remapea
        // por clave o se limpia la selección para que no quede ninguna línea
        // dibujada hacia una tarjeta que ya no existe.
        if (_selectedProcess is not null
            && !ReferenceEquals(processByKey.GetValueOrDefault(_selectedProcess.Key), _selectedProcess))
        {
            SelectedProcess = processByKey.TryGetValue(_selectedProcess.Key, out var current)
                ? current
                : null;
        }

        if (_draggingProcess is not null
            && !ReferenceEquals(processByKey.GetValueOrDefault(_draggingProcess.Key), _draggingProcess))
        {
            DraggingProcess = processByKey.TryGetValue(_draggingProcess.Key, out var currentDrag)
                ? currentDrag
                : null;
        }
    }

    /// <summary>
    /// Sincroniza <paramref name="target"/> con <paramref name="source"/>
    /// reutilizando los ítems existentes por clave (sin Clear+Add), para que
    /// los contenedores visuales —y las líneas ancladas a ellos— se conserven
    /// entre emisiones.
    /// </summary>
    private static void ReconcileCollection<TItem, TData>(
        ObservableCollection<TItem> target,
        IReadOnlyList<TData> source,
        Func<TData, string> dataKey,
        Func<TItem, string> itemKey,
        Action<TItem, TData> update,
        Func<TData, TItem> factory)
        where TItem : class
    {
        if (source.Count == 0)
        {
            target.Clear();
            return;
        }

        var existingByKey = new Dictionary<string, TItem>(StringComparer.Ordinal);
        foreach (var item in target)
        {
            var key = itemKey(item);
            if (!existingByKey.ContainsKey(key))
                existingByKey[key] = item;
        }

        var desired = new List<TItem>(source.Count);
        var desiredKeys = new HashSet<string>(StringComparer.Ordinal);

        foreach (var data in source)
        {
            var key = dataKey(data);
            if (!desiredKeys.Add(key)) continue;

            if (existingByKey.TryGetValue(key, out var item))
            {
                update(item, data);
                desired.Add(item);
            }
            else
            {
                var created = factory(data);
                update(created, data);
                desired.Add(created);
            }
        }

        for (var i = target.Count - 1; i >= 0; i--)
        {
            if (!desired.Contains(target[i]))
                target.RemoveAt(i);
        }

        for (var i = 0; i < desired.Count; i++)
        {
            var wanted = desired[i];
            if (i < target.Count && ReferenceEquals(target[i], wanted)) continue;

            var currentIndex = target.IndexOf(wanted);
            if (currentIndex >= 0)
                target.Move(currentIndex, i);
            else
                target.Insert(i, wanted);
        }
    }

    #endregion

    #region Normalization

    /// <summary>
    /// Garantiza que la vista nunca muestre duplicados: agrupa dispositivos por
    /// <see cref="AudioDevice.Id"/> (conservando el orden de primera aparición),
    /// conserva el de mejor estado y normaliza sus sesiones. Solo reconstruye
    /// el dispositivo cuando hay algo que normalizar.
    /// </summary>
    private static IReadOnlyList<TDevice> NormalizeDevices<TDevice>(
        IReadOnlyList<TDevice> devices,
        Func<string, string, AudioDeviceState, IReadOnlyList<AudioSession>, TDevice> factory)
        where TDevice : AudioDevice
    {
        if (devices.Count == 0) return devices;

        var order = new List<string>();
        var groups = new Dictionary<string, List<TDevice>>(StringComparer.Ordinal);

        foreach (var device in devices)
        {
            if (device is null) continue;

            if (!groups.TryGetValue(device.Id, out var group))
            {
                group = [];
                groups[device.Id] = group;
                order.Add(device.Id);
            }

            group.Add(device);
        }

        var result = new List<TDevice>(groups.Count);

        foreach (var id in order)
        {
            var group = groups[id];

            var best = group[0];
            var bestRank = DeviceStateRank(best.State);
            for (var i = 1; i < group.Count; i++)
            {
                var rank = DeviceStateRank(group[i].State);
                if (rank < bestRank)
                {
                    best = group[i];
                    bestRank = rank;
                }
            }

            // Unión de sesiones de todos los duplicados (sin perder las que
            // solo aparezcan en una copia descartada), normalizadas.
            var allSessions = new List<AudioSession>();
            foreach (var device in group)
                allSessions.AddRange(device.Sessions);

            var normalizedSessions = NormalizeSessions(allSessions, out var sessionsChanged);

            if (group.Count == 1 && !sessionsChanged)
            {
                result.Add(best);
            }
            else
            {
                result.Add(factory(best.Id, best.FriendlyName, best.State, normalizedSessions));
            }
        }

        return result;
    }

    /// <summary>
    /// Deduplica sesiones por identidad visible (PID, nombre y marca de sistema),
    /// conservando el orden de primera aparición y quedándose con el mejor
    /// estado. Si no hay duplicados devuelve la lista original.
    /// </summary>
    private static IReadOnlyList<AudioSession> NormalizeSessions(
        IReadOnlyList<AudioSession> sessions,
        out bool changed)
    {
        changed = false;
        if (sessions.Count == 0) return sessions;

        var order = new List<(int ProcessId, bool IsSystem, string ProcessName)>();
        var groups = new Dictionary<(int ProcessId, bool IsSystem, string ProcessName), List<AudioSession>>();

        foreach (var session in sessions)
        {
            if (session is null) continue;

            var key = (session.ProcessId, session.IsSystem, session.ProcessName);
            if (!groups.TryGetValue(key, out var group))
            {
                group = [];
                groups[key] = group;
                order.Add(key);
            }

            group.Add(session);
        }

        var result = new List<AudioSession>(groups.Count);

        foreach (var key in order)
        {
            var group = groups[key];
            if (group.Count > 1) changed = true;

            var best = group[0];
            var bestRank = SessionStateRank(best.State);
            for (var i = 1; i < group.Count; i++)
            {
                var rank = SessionStateRank(group[i].State);
                if (rank < bestRank)
                {
                    best = group[i];
                    bestRank = rank;
                }
            }

            result.Add(best);
        }

        return changed ? result : sessions;
    }

    private static int DeviceStateRank(AudioDeviceState state) => state switch
    {
        AudioDeviceState.Active => 0,
        AudioDeviceState.Unplugged => 1,
        AudioDeviceState.NotPresent => 2,
        AudioDeviceState.Disabled => 3,
        _ => 4
    };

    private static int SessionStateRank(AudioSessionState state) => state switch
    {
        AudioSessionState.Active => 0,
        AudioSessionState.Inactive => 1,
        AudioSessionState.Expired => 2,
        _ => 3
    };

    #endregion

    public void Dispose()
    {
        _outputSubscription.Dispose();
        _inputSubscription.Dispose();
        _routeOutput?.Dispose();
    }
}
