using AudioRouter.Core.Domain.Models;
using NAudio.CoreAudioApi;

namespace AudioRouter.Infrastructure.Windows.CoreAudio;

public static class AudioDeviceMapper
{
    public static AudioOutputDevice OutputToDomain(MMDevice device)
    {
        return new AudioOutputDevice(device.ID, device.FriendlyName, AudioDeviceStateFactory.Create(device.State));
    }

    public static AudioInputDevice InputToDomain(MMDevice device)
    {
        return new AudioInputDevice(device.ID, device.FriendlyName, AudioDeviceStateFactory.Create(device.State));
    }
}