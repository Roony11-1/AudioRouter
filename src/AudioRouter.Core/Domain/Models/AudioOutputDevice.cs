namespace AudioRouter.Core.Domain.Models;

public sealed class AudioOutputDevice(
    string id, 
    string fiendlyName, 
    AudioDeviceState state,
    IReadOnlyList<AudioSesion> sessions) : AudioDevice(id, fiendlyName, state, sessions)
{
    
}