using AudioRouter.Core.Domain.Models;

namespace AudioRouter.Infrastructure.Windows.CoreAudio;

public static class AudioSessionStateFactory
{
    public static AudioSessionState Create(NAudio.CoreAudioApi.Interfaces.AudioSessionState state)
    {
        return state switch
        {
            NAudio.CoreAudioApi.Interfaces.AudioSessionState.AudioSessionStateActive => new AudioSessionState.Active(),
            NAudio.CoreAudioApi.Interfaces.AudioSessionState.AudioSessionStateExpired => new AudioSessionState.Expired(),
            NAudio.CoreAudioApi.Interfaces.AudioSessionState.AudioSessionStateInactive => new AudioSessionState.Inactive(),

            _ => throw new ArgumentOutOfRangeException(nameof(state), state, "Unsupported audio session state.")
        };
    }
}