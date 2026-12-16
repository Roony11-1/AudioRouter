namespace AudioRouter.Core.Domain.Models;

public sealed class AudioOutputDevice(
    string id, 
    string fiendlyName, 
    AudioDeviceState state) : AudioDevice(id, fiendlyName, state)
{
    
}