using AudioRouter.Core.Application.Interfaces;
using AudioRouter.Core.Domain.Models;

namespace AudioRouter.Core.Application.UseCases;

public sealed class GetOutputDevices(IAudioDeviceProvider provider)
{
    private readonly IAudioDeviceProvider _provider = provider;

    public IReadOnlyList<AudioDevice> Execute()
    {
        return [.. _provider.GetOutputDevices()
            .OrderBy(device => device.State switch
            {
                AudioDeviceState.Active => 0,
                AudioDeviceState.Unplugged => 1,
                AudioDeviceState.NotPresent => 2,
                _ => 3
            })];
    }
}