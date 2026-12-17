using AudioRouter.Core.Domain.Models;

namespace AudioRouter.Desktop.ViewModel;

public sealed class InputDeviceItemViewModel(AudioInputDevice device)
    : AudioDeviceItemViewModel(device.Id, device.FriendlyName, device.State, device.Sessions)
{
    public void Update(AudioInputDevice device) => UpdateCore(device.FriendlyName, device.State, device.Sessions);
}
