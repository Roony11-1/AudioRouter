using AudioRouter.Core.Domain.Models;
using NAudio.CoreAudioApi;

namespace AudioRouter.Infrastructure.Windows.CoreAudio;

public static class AudioDeviceMapper
{
    public static AudioDevice ToDomain(MMDevice device)
    {
        return new AudioDevice(device.ID, device.FriendlyName, AudioDeviceStateFactory.Create(device.State));
    }
}