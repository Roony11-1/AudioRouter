namespace AudioRouter.Core.Domain.Models;

public abstract class AudioDevice(
    string id, 
    string fiendlyName, 
    AudioDeviceState state,
    IReadOnlyList<AudioSession> sessions)
{
    public string Id { get; private set; } = id;
    public string FriendlyName { get; private set; } = fiendlyName;
    public AudioDeviceState State { get; private set; } = state;
    public IReadOnlyList<AudioSession> Sessions { get; } = sessions;

}