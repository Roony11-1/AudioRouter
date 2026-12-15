using AudioRouter.Core.Application.Interfaces;
using AudioRouter.Core.Domain.Models;
using NAudio.CoreAudioApi;

namespace AudioRouter.Infrastructure.Windows.CoreAudio;

public sealed class NAudioDeviceProvider(MMDeviceEnumerator enumerator) : IAudioDeviceProvider
{
    private readonly MMDeviceEnumerator _enumerator = enumerator;

    public IReadOnlyList<AudioDevice> GetOutputDevices()
    {
        return [.. _enumerator
            .EnumerateAudioEndPoints(DataFlow.Render, DeviceState.All)
            .Select(AudioDeviceMapper.ToDomain)];
    }
}