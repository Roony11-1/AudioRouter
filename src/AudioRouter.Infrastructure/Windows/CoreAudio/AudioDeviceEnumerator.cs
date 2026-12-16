using AudioRouter.Core.Domain.Models;
using NAudio.CoreAudioApi;

namespace AudioRouter.Infrastructure.Windows.CoreAudio;

internal sealed class AudioDeviceEnumerator(MMDeviceEnumerator enumerator)
{
    private readonly MMDeviceEnumerator _enumerator = enumerator;

    public IReadOnlyList<AudioOutputDevice> GetOutputDevices()
    {
        using var devices = _enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.All);

        return [.. devices.Select(device =>
        {
            using (device)
                return AudioDeviceMapper.OutputToDomain(device);
        })];
    }

    public IReadOnlyList<AudioInputDevice> GetInputDevices()
    {
        using var devices = _enumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.All);

        return [.. devices.Select(device =>
        {
            using (device)
                return AudioDeviceMapper.InputToDomain(device);
        })];
    }
}