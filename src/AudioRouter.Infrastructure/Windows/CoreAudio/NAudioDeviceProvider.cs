using System.Diagnostics;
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
            var deviceNotifier = new AudioDeviceChangeNotifier(enumerator, flow);
            AudioSessionChangeNotifier sessionNotifier;
            try
            {
                sessionNotifier = new AudioSessionChangeNotifier(enumerator, flow);
            }
            catch
            {
                deviceNotifier.Dispose();
                throw;
            }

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

            // Todo cambio de dispositivo dispara además un resync de los
            // endpoints activos del notifier de sesiones (endpoints
            // conectados/activados con la app en marcha quedan cubiertos).
            var deviceChanges = Observable.FromEvent(
                    h => deviceNotifier.Changed += h,
                    h => deviceNotifier.Changed -= h)
                .Do(_ => sessionNotifier.QueueResync());

            var sessionChanges = Observable.FromEvent(
                h => sessionNotifier.Changed += h,
                h => sessionNotifier.Changed -= h);

            // Los cambios de volumen disparan ráfagas de eventos: el Throttle
            // agrupa la ráfaga en una única emisión del snapshot.
            var subscription = deviceChanges
                .Merge(sessionChanges)
                .Throttle(TimeSpan.FromMilliseconds(100))
                .Subscribe(_ => Emit(), ex => Debug.WriteLine(ex));

            Emit(); // estado inicial, inmediato y sin throttle

            return Disposable.Create(() =>
            {
                lock (gate)
                {
                    if (disposed) return;
                    disposed = true;
                }

                subscription.Dispose();
                sessionNotifier.Dispose();
                deviceNotifier.Dispose();
            });
        });
    }
}
