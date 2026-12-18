using System.Reactive.Linq;
using AudioRouter.Core.Application.Interfaces;
using AudioRouter.Core.Domain.Models;

namespace AudioRouter.Core.Application.UseCases;

public sealed class GetInputDevices(IAudioDeviceProvider provider)
{
    private readonly IAudioDeviceProvider _provider = provider;

    public IObservable<IReadOnlyList<AudioInputDevice>> Execute() =>
        _provider.ObserveInputDevices()
            .Select(AudioDeviceOrdering.ByState);
}