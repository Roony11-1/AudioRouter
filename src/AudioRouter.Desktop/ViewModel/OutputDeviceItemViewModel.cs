using AudioRouter.Core.Domain.Models;

namespace AudioRouter.Desktop.ViewModel;

public sealed class OutputDeviceItemViewModel(
    AudioOutputDevice device,
    Action<string, float>? volumeChanged = null,
    float? initialVolume = null,
    Action<string, bool>? muteChanged = null,
    bool? initialMute = null)
    : AudioDeviceItemViewModel(
        device.Id,
        device.FriendlyName,
        device.State,
        device.Sessions,
        volumeChanged,
        initialVolume,
        supportsVolume: true,
        muteChanged,
        initialMute)
{
    public void Update(AudioOutputDevice device) => UpdateCore(device.FriendlyName, device.State, device.Sessions);
}
