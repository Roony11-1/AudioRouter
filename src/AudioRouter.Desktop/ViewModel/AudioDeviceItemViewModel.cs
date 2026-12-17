using AudioRouter.Core.Domain.Models;

namespace AudioRouter.Desktop.ViewModel;

/// <summary>
/// Ítem de dispositivo para la vista (entrada o salida). Se reutiliza entre
/// snapshots por <see cref="Id"/> para que los contenedores visuales y las
/// líneas del canvas no parpadeen en cada emisión.
/// </summary>
public abstract class AudioDeviceItemViewModel : ViewModelBase
{
    private string _friendlyName;
    private AudioDeviceState _state;
    private IReadOnlyList<AudioSession> _sessions;
    private bool _isSelected;
    private bool _isDropTarget;

    protected AudioDeviceItemViewModel(
        string id,
        string friendlyName,
        AudioDeviceState state,
        IReadOnlyList<AudioSession> sessions)
    {
        Id = id;
        _friendlyName = friendlyName;
        _state = state;
        _sessions = sessions;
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

    /// <summary>Solo los dispositivos de salida exponen volumen maestro.</summary>
    public virtual bool SupportsVolume => false;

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

    /// <summary>
    /// Preparado para la futura interacción de enrutamiento (p. ej. marcar el
    /// dispositivo de salida destino desde la UI).
    /// </summary>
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
