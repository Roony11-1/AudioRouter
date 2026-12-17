using AudioRouter.Core.Domain.Models;

namespace AudioRouter.Desktop.ViewModel;

public sealed class OutputDeviceItemViewModel : AudioDeviceItemViewModel
{
    private readonly Action<string, float>? _volumeChanged;
    private float _volume;
    private bool _hasVolume;

    public OutputDeviceItemViewModel(
        AudioOutputDevice device,
        Action<string, float>? volumeChanged = null,
        float? initialVolume = null)
        : base(device.Id, device.FriendlyName, device.State, device.Sessions)
    {
        _volumeChanged = volumeChanged;
        if (initialVolume is not null)
            SetVolumeFromSource(initialVolume.Value);
    }

    public override bool SupportsVolume => true;

    public bool HasVolume => _hasVolume;

    public float Volume
    {
        get => _volume;
        private set
        {
            if (SetProperty(ref _volume, value))
                OnPropertyChanged(nameof(VolumePercent));
        }
    }

    /// <summary>Volumen maestro del endpoint (0-100), editable desde la UI.</summary>
    public double VolumePercent
    {
        get => Math.Clamp(Volume, 0f, 1f) * 100d;
        set
        {
            var next = (float)Math.Clamp(value / 100d, 0d, 1d);
            if (Math.Abs(next - _volume) < 0.0005f) return;

            _hasVolume = true;
            Volume = next;
            _volumeChanged?.Invoke(Id, next);
        }
    }

    public void Update(AudioOutputDevice device)
    {
        UpdateCore(device.FriendlyName, device.State, device.Sessions);
    }

    public void SetVolumeFromSource(float volume)
    {
        _hasVolume = true;
        Volume = Math.Clamp(volume, 0f, 1f);
    }
}
