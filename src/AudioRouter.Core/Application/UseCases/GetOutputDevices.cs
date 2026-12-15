// Core/Application/UseCases/GetOutputDevices.cs
using System.Reactive.Linq;
using AudioRouter.Core.Application.Interfaces;
using AudioRouter.Core.Domain.Models;

namespace AudioRouter.Core.Application.UseCases;

public sealed class GetOutputDevices(IAudioDeviceProvider provider)
{
    private readonly IAudioDeviceProvider _provider = provider;

    public IObservable<IReadOnlyList<AudioDevice>> Execute() =>
        _provider.ObserveOutputDevices()
            .Select(AudioDeviceOrdering.ByState);
}