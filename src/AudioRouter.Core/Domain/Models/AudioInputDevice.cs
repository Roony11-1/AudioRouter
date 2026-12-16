namespace AudioRouter.Core.Domain.Models;

public sealed class AudioInputDevice(
    string id,
    string friendlyName,
    AudioDeviceState state) : AudioDevice(id, friendlyName, state)
{
    
}