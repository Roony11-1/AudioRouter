using AudioRouter.Core.Domain.Models;
using NAudio.CoreAudioApi;

namespace AudioRouter.Infrastructure.Windows.CoreAudio;

internal sealed class AudioDeviceEnumerator(MMDeviceEnumerator enumerator)
{
    private readonly MMDeviceEnumerator _enumerator = enumerator;

    public IReadOnlyList<AudioDevice> GetOutputDevices()
    {
        using var devices = _enumerator.EnumerateAudioEndPoints(
            DataFlow.Render,
            DeviceState.All);

        return [.. devices.Select(device =>
        {
            using (device)
                return AudioDeviceMapper.ToDomain(device);
        })];
    }
}