using AudioRouter.Core.Domain.Models;

namespace AudioRouter.Core.Application.Interfaces;

public interface IAudioDeviceProvider
{
    IReadOnlyList<AudioDevice> GetOutputDevices();
}