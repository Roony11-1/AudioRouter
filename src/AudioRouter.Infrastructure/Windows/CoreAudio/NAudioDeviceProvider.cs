using AudioRouter.Core.Application.Interfaces;
using AudioRouter.Core.Domain.Models;
using NAudio.CoreAudioApi;

namespace AudioRouter.Infrastructure.Windows.CoreAudio;

public sealed class NAudioDeviceProvider() : IAudioDeviceProvider
{
    public IReadOnlyList<AudioDevice> GetOutputDevices()
    {
        using var enumerator = new MMDeviceEnumerator();

        return [.. enumerator
            .EnumerateAudioEndPoints(DataFlow.Render, DeviceState.All)
            .Select(NAudioDeviceMapper.ToDomain)];
    }
}