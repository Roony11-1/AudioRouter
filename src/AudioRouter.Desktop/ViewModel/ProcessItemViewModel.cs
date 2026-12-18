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
    Action<ProcessItemViewModel, float>? volumeChanged = null,
    Action<ProcessItemViewModel, bool>? muteChanged = null) : ViewModelBase
{
    /// <summary>Sesión de este proceso en un dispositivo concreto.</summary>
    public sealed record SessionOnDevice(
        string DeviceId,
        string DeviceName,
        AudioSessionState State,
        float Volume,
        bool IsOutput);

    private readonly Action<ProcessItemViewModel, float>? _volumeChanged = volumeChanged;
    private readonly Action<ProcessItemViewModel, bool>? _muteChanged = muteChanged;
    private AudioSessionState? _state;
    private float _volume;
    private bool _isMuted;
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
    /// Los procesos reales con sesión activa o inactiva pueden arrastrarse y
    /// enrutarse (una app en pausa sigue siendo controlable); las expiradas y
    /// las de sistema son solo informativas.
    /// </summary>
    public bool CanRoute => !IsSystem && ProcessId > 0
        && State is AudioSessionState.Active or AudioSessionState.Inactive;

    public float Volume
    {
        get => _volume;
        private set
        {
            if (SetProperty(ref _volume, value))
            {
                OnPropertyChanged(nameof(VolumePercent));
                OnPropertyChanged(nameof(VolumePercentText));
                OnPropertyChanged(nameof(VolumeDecibelsText));
            }
        }
    }

    /// <summary>Porcentaje perceptual legible ("90%") o "Muted".</summary>
    public string VolumePercentText => VolumeScale.FormatPercent(Volume, IsMuted);

    /// <summary>Nivel en decibelios ("-6 dB") o "Muted".</summary>
    public string VolumeDecibelsText => VolumeScale.FormatDecibels(Volume, IsMuted);

    /// <summary>
    /// Posición perceptual del slider (0-100, escala logarítmica suave -24..0 dB)
    /// correspondiente al volumen relativo del proceso. Es independiente del
    /// volumen maestro del dispositivo de salida.
    /// </summary>
    public double VolumePercent
    {
        get => VolumeScale.ToPercent(Volume);
        set
        {
            var next = VolumeScale.ToAmplitude(value);
            if (Math.Abs(next - _volume) < 0.00001f) return;

            _volume = next;
            OnPropertyChanged(nameof(Volume));
            OnPropertyChanged(nameof(VolumePercent));
            OnPropertyChanged(nameof(VolumePercentText));
            OnPropertyChanged(nameof(VolumeDecibelsText));
            _volumeChanged?.Invoke(this, next);
        }
    }

    /// <summary>Silenciado de todas las sesiones del proceso.</summary>
    public bool IsMuted
    {
        get => _isMuted;
        set
        {
            if (_isMuted == value) return;
            _isMuted = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(VolumePercentText));
            OnPropertyChanged(nameof(VolumeDecibelsText));
            _muteChanged?.Invoke(this, value);
        }
    }

    public void SetMuteFromSource(bool muted)
    {
        if (_isMuted == muted) return;
        _isMuted = muted;
        OnPropertyChanged(nameof(IsMuted));
        OnPropertyChanged(nameof(VolumePercentText));
        OnPropertyChanged(nameof(VolumeDecibelsText));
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
        SetMuteFromSource(representative.IsMuted);
        InputDeviceIds = inputDeviceIds;
        OutputDeviceIds = outputDeviceIds;
        InputSessions = inputSessions;
        OutputSessions = outputSessions;
        ActualOutputDeviceIds = actualOutputDeviceIds;
    }
}
