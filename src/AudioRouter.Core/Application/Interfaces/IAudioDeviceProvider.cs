using AudioRouter.Core.Domain.Models;

namespace AudioRouter.Core.Application.Interfaces;

public interface IAudioDeviceProvider
{
    IObservable<IReadOnlyList<AudioOutputDevice>> ObserveOutputDevices();
    IObservable<IReadOnlyList<AudioInputDevice>> ObserveInputDevices();
}