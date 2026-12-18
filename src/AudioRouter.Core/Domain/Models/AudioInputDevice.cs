namespace AudioRouter.Core.Domain.Models;

public sealed class AudioInputDevice(
    string id,
    string friendlyName,
    AudioDeviceState state,
    IReadOnlyList<AudioSession> sessions) : AudioDevice(id, friendlyName, state, sessions)
{
    
}