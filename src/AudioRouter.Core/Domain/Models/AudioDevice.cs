namespace AudioRouter.Core.Domain.Models;

public abstract class AudioDevice(
    string id, 
    string fiendlyName, 
    AudioDeviceState state,
    IReadOnlyList<AudioSesion> sessions)
{
    public string Id { get; private set; } = id;
    public string FriendlyName { get; private set; } = fiendlyName;
    public AudioDeviceState State { get; private set; } = state;
    public IReadOnlyList<AudioSesion> Sessions { get; } = sessions;

}