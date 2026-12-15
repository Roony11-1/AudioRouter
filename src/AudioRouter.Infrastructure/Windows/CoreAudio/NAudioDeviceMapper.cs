using AudioRouter.Core.Domain.Models;
using NAudio.CoreAudioApi;

namespace AudioRouter.Infrastructure.Windows.CoreAudio;

public static class NAudioDeviceMapper
{
    public static AudioDevice ToDomain(MMDevice device)
    {
        return new AudioDevice(device.ID, device.FriendlyName, NAudioDeviceStateFactory.Create(device.State));
    }
}