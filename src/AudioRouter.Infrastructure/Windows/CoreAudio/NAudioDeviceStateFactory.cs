using AudioRouter.Core.Domain.Models;
using NAudio.CoreAudioApi;

namespace AudioRouter.Infrastructure.Windows.CoreAudio;

public static class NAudioDeviceStateFactory
{
    public static AudioDeviceState Create(DeviceState state)
    {
        return state switch
        {
            DeviceState.Active => new AudioDeviceState.Active(),
            DeviceState.Unplugged => new AudioDeviceState.Unplugged(),
            DeviceState.NotPresent => new AudioDeviceState.NotPresent(),

            _ => throw new ArgumentOutOfRangeException(nameof(state), state, "Unsupported audio device state.")
        };
    }
}