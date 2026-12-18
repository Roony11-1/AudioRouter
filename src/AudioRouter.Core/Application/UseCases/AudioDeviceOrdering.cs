using AudioRouter.Core.Domain.Models;

namespace AudioRouter.Core.Application.UseCases;

internal static class AudioDeviceOrdering
{
    public static IReadOnlyList<TDevice> ByState<TDevice>(IEnumerable<TDevice> devices) where TDevice : AudioDevice =>
        [.. devices.OrderBy(device => device.State switch
        {
            AudioDeviceState.Active => 0,
            AudioDeviceState.Unplugged => 1,
            AudioDeviceState.NotPresent => 2,
            AudioDeviceState.Disabled => 3,
            _ => 4
        })];
}