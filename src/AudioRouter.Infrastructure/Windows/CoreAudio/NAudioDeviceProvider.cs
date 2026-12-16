using System.Reactive.Disposables;
using System.Reactive.Linq;
using AudioRouter.Core.Application.Interfaces;
using AudioRouter.Core.Domain.Models;
using NAudio.CoreAudioApi;

namespace AudioRouter.Infrastructure.Windows.CoreAudio;

public sealed class NAudioDeviceProvider(MMDeviceEnumerator enumerator) : IAudioDeviceProvider
{
    private readonly AudioDeviceEnumerator _enumerator = new(enumerator);

    public IObservable<IReadOnlyList<AudioOutputDevice>> ObserveOutputDevices()
        => Observe(
            DataFlow.Render,
            () => _enumerator.GetOutputDevices());

    public IObservable<IReadOnlyList<AudioInputDevice>> ObserveInputDevices()
        => Observe(
            DataFlow.Capture,
            () => _enumerator.GetInputDevices());

    private IObservable<IReadOnlyList<TDevice>> Observe<TDevice>(
        DataFlow flow,
        Func<IReadOnlyList<TDevice>> snapshot)
    {
        return Observable.Create<IReadOnlyList<TDevice>>(observer =>
        {
            var notifier = new AudioDeviceChangeNotifier(enumerator, flow);
            var gate = new Lock();
            var disposed = false;

            void Emit()
            {
                lock (gate)
                {
                    if (disposed) return;

                    try
                    {
                        observer.OnNext(snapshot());
                    }
                    catch (Exception ex)
                    {
                        observer.OnError(ex);
                    }
                }
            }

            notifier.Changed += Emit;

            Emit(); // estado inicial

            return Disposable.Create(() =>
            {
                lock (gate)
                {
                    if (disposed) return;
                    disposed = true;
                }

                notifier.Changed -= Emit;
                notifier.Dispose();
            });
        });
    }
}