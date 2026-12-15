using AudioRouter.Core.Domain.Models;

namespace AudioRouter.Core.Application.UseCases;

internal static class AudioDeviceOrdering
{
    public static IReadOnlyList<AudioDevice> ByState(IEnumerable<AudioDevice> devices) =>
        [.. devices.OrderBy(device => device.State switch
        {
            AudioDeviceState.Active => 0,
            AudioDeviceState.Unplugged => 1,
            AudioDeviceState.NotPresent => 2,
            _ => 3
        })];
}