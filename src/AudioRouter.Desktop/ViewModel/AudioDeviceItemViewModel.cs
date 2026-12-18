using AudioRouter.Core.Domain.Models;

namespace AudioRouter.Desktop.ViewModel;

/// <summary>
/// Ítem de dispositivo para la vista (entrada o salida). Se reutiliza entre
/// snapshots por <see cref="Id"/> para que los contenedores visuales y las
/// líneas del canvas no parpadeen en cada emisión.
///
/// Entradas y salidas comparten la misma lógica: estado disponible, conteo de
/// sesiones y volumen maestro del endpoint.
/// </summary>
public abstract class AudioDeviceItemViewModel : ViewModelBase
{
    private readonly Action<string, float>? _volumeChanged;
    private readonly Action<string, bool>? _muteChanged;
    private string _friendlyName;
    private AudioDeviceState _state;
    private IReadOnlyList<AudioSession> _sessions;
    private bool _isSelected;
    private bool _isDropTarget;
    private float _volume;
    private bool _hasVolume;
    private bool _hasMute;
    private bool _isMuted;

    protected AudioDeviceItemViewModel(
        string id,
        string friendlyName,
        AudioDeviceState state,
        IReadOnlyList<AudioSession> sessions,
        Action<string, float>? volumeChanged = null,
        float? initialVolume = null,
        bool supportsVolume = false,
        Action<string, bool>? muteChanged = null,
        bool? initialMute = null)
    {
        Id = id;
        _friendlyName = friendlyName;
        _state = state;
        _sessions = sessions;
        _volumeChanged = volumeChanged;
        _muteChanged = muteChanged;
        SupportsVolume = supportsVolume;

        if (initialVolume is not null)
            SetVolumeFromSource(initialVolume.Value);

        if (initialMute is not null)
            SetMuteFromSource(initialMute.Value);
    }

    public string Id { get; }

    public string FriendlyName
    {
        get => _friendlyName;
        private set => SetProperty(ref _friendlyName, value);
    }

    public AudioDeviceState State
    {
        get => _state;
        private set
        {
            if (SetProperty(ref _state, value))
                OnPropertyChanged(nameof(IsAvailable));
        }
    }

    public bool IsAvailable => State.IsAvaliable;

    /// <summary>Entradas y salidas exponen volumen maestro del endpoint.</summary>
    public bool SupportsVolume { get; }

    public bool HasVolume => _hasVolume;

    public bool HasMute => _hasMute;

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

    /// <summary>Porcentaje lineal como Windows ("39%") o "Muted".</summary>
    public string VolumePercentText => VolumeScale.FormatPercentLinear(Volume, IsMuted);

    /// <summary>Nivel en decibelios ("-6 dB") o "Muted".</summary>
    public string VolumeDecibelsText => VolumeScale.FormatDecibels(Volume, IsMuted);

    /// <summary>
    /// Posición del slider (0-100) del volumen maestro del endpoint en escala
    /// LINEAL 1:1 con el scalar de Windows: coincide con el % del flyout de
    /// Windows y con lo que hacen las teclas Fn+↑/↓.
    /// </summary>
    public double VolumePercent
    {
        get => VolumeScale.ToPercentLinear(Volume);
        set
        {
            var next = VolumeScale.ToAmplitudeLinear(value);
            if (Math.Abs(next - _volume) < 0.00001f) return;

            _hasVolume = true;
            Volume = next;
            _volumeChanged?.Invoke(Id, next);
        }
    }

    /// <summary>Silenciado maestro del endpoint.</summary>
    public bool IsMuted
    {
        get => _isMuted;
        set
        {
            if (_isMuted == value) return;
            _isMuted = value;
            _hasMute = true;
            OnPropertyChanged();
            OnPropertyChanged(nameof(VolumePercentText));
            OnPropertyChanged(nameof(VolumeDecibelsText));
            _muteChanged?.Invoke(Id, value);
        }
    }

    public IReadOnlyList<AudioSession> Sessions
    {
        get => _sessions;
        private set
        {
            if (SetProperty(ref _sessions, value))
                OnPropertyChanged(nameof(SessionsCount));
        }
    }

    public int SessionsCount => Sessions.Count;

    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }

    /// <summary>Hay un proceso arrastrado sobre este dispositivo (zona de drop).</summary>
    public bool IsDropTarget
    {
        get => _isDropTarget;
        set => SetProperty(ref _isDropTarget, value);
    }

    public void SetVolumeFromSource(float volume)
    {
        _hasVolume = true;
        Volume = Math.Clamp(volume, 0f, 1f);
    }

    public void SetMuteFromSource(bool muted)
    {
        _hasMute = true;
        if (_isMuted == muted) return;
        _isMuted = muted;
        OnPropertyChanged(nameof(IsMuted));
        OnPropertyChanged(nameof(VolumePercentText));
        OnPropertyChanged(nameof(VolumeDecibelsText));
    }

    protected void UpdateCore(
        string friendlyName,
        AudioDeviceState state,
        IReadOnlyList<AudioSession> sessions)
    {
        FriendlyName = friendlyName;
        State = state;
        Sessions = sessions;
    }
}
