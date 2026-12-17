using AudioRouter.Core.Domain.Models;

namespace AudioRouter.Desktop.ViewModel;

/// <summary>
/// Nodo central del grafo: un proceso (con sus sesiones) que conecta
/// dispositivos de entrada y de salida. Conserva, por dispositivo, la
/// información de cada sesión (<see cref="SessionOnDevice"/>) para que una
/// futura interacción de enrutamiento pueda actuar sobre la sesión concreta
/// que hoy suena en cada salida.
/// </summary>
public sealed class ProcessItemViewModel(
    int processId,
    string processName,
    bool isSystem,
    Action<ProcessItemViewModel, float>? volumeChanged = null) : ViewModelBase
{
    /// <summary>Sesión de este proceso en un dispositivo concreto.</summary>
    public sealed record SessionOnDevice(
        string DeviceId,
        string DeviceName,
        AudioSessionState State,
        float Volume,
        bool IsOutput);

    private readonly Action<ProcessItemViewModel, float>? _volumeChanged = volumeChanged;
    private AudioSessionState? _state;
    private float _volume;
    private IReadOnlyList<string> _inputDeviceIds = [];
    private IReadOnlyList<string> _outputDeviceIds = [];
    private IReadOnlyList<SessionOnDevice> _inputSessions = [];
    private IReadOnlyList<SessionOnDevice> _outputSessions = [];
    private IReadOnlyList<string> _actualOutputDeviceIds = [];
    private bool _isSelected;
    private bool _isRouting;
    private string? _routingTargetName;

    public int ProcessId { get; } = processId;

    public string ProcessName { get; } = processName;

    public bool IsSystem { get; } = isSystem;

    /// <summary>Clave estable del proceso/instancia visible.</summary>
    public string Key => $"{ProcessId}|{(IsSystem ? 1 : 0)}|{ProcessName}";

    public AudioSessionState? State
    {
        get => _state;
        private set
        {
            if (SetProperty(ref _state, value))
            {
                OnPropertyChanged(nameof(IsAvailable));
                OnPropertyChanged(nameof(CanRoute));
            }
        }
    }

    public bool IsAvailable => State?.IsAvaliable ?? false;

    /// <summary>
    /// Solo las sesiones disponibles de procesos reales pueden arrastrarse y
    /// enrutarse; el resto es informativo.
    /// </summary>
    public bool CanRoute => IsAvailable && !IsSystem && ProcessId > 0;

    public float Volume
    {
        get => _volume;
        private set
        {
            if (SetProperty(ref _volume, value))
                OnPropertyChanged(nameof(VolumePercent));
        }
    }

    /// <summary>
    /// Volumen relativo del proceso (0-100), editable desde la tarjeta. Es
    /// independiente del volumen maestro del dispositivo de salida.
    /// </summary>
    public double VolumePercent
    {
        get => Math.Clamp(Volume, 0f, 1f) * 100d;
        set
        {
            var next = (float)Math.Clamp(value / 100d, 0d, 1d);
            if (Math.Abs(next - _volume) < 0.0005f) return;

            _volume = next;
            OnPropertyChanged(nameof(Volume));
            OnPropertyChanged(nameof(VolumePercent));
            _volumeChanged?.Invoke(this, next);
        }
    }

    public IReadOnlyList<string> InputDeviceIds
    {
        get => _inputDeviceIds;
        private set => SetProperty(ref _inputDeviceIds, value);
    }

    public IReadOnlyList<string> OutputDeviceIds
    {
        get => _outputDeviceIds;
        private set => SetProperty(ref _outputDeviceIds, value);
    }

    public IReadOnlyList<SessionOnDevice> InputSessions
    {
        get => _inputSessions;
        private set => SetProperty(ref _inputSessions, value);
    }

    public IReadOnlyList<SessionOnDevice> OutputSessions
    {
        get => _outputSessions;
        private set => SetProperty(ref _outputSessions, value);
    }

    /// <summary>
    /// Preparado para la futura interacción de enrutamiento (p. ej. seleccionar
    /// el proceso y luego el dispositivo de salida destino).
    /// </summary>
    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }

    /// <summary>Salidas reales según el último snapshot (sin overlay de ruta deseada).</summary>
    public IReadOnlyList<string> ActualOutputDeviceIds
    {
        get => _actualOutputDeviceIds;
        private set => SetProperty(ref _actualOutputDeviceIds, value);
    }

    /// <summary>Hay un enrutado en curso hacia <see cref="RoutingTargetName"/>.</summary>
    public bool IsRouting
    {
        get => _isRouting;
        set => SetProperty(ref _isRouting, value);
    }

    public string? RoutingTargetName
    {
        get => _routingTargetName;
        set => SetProperty(ref _routingTargetName, value);
    }

    internal void Update(
        AudioSession representative,
        IReadOnlyList<string> inputDeviceIds,
        IReadOnlyList<string> outputDeviceIds,
        IReadOnlyList<SessionOnDevice> inputSessions,
        IReadOnlyList<SessionOnDevice> outputSessions,
        IReadOnlyList<string> actualOutputDeviceIds)
    {
        State = representative.State;
        Volume = representative.Volume;
        InputDeviceIds = inputDeviceIds;
        OutputDeviceIds = outputDeviceIds;
        InputSessions = inputSessions;
        OutputSessions = outputSessions;
        ActualOutputDeviceIds = actualOutputDeviceIds;
    }
}
