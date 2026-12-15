using System.Reactive.Disposables;
using System.Reactive.Linq;
using AudioRouter.Core.Application.Interfaces;
using AudioRouter.Core.Domain.Models;
using NAudio.CoreAudioApi;

namespace AudioRouter.Infrastructure.Windows.CoreAudio;

public sealed class NAudioDeviceProvider(MMDeviceEnumerator enumerator) : IAudioDeviceProvider
{
    private readonly AudioDeviceEnumerator _enumerator = new(enumerator);

    public IObservable<IReadOnlyList<AudioDevice>> ObserveOutputDevices()
    {
        return Observable.Create<IReadOnlyList<AudioDevice>>(observer =>
        {
            var notifier = new AudioDeviceChangeNotifier(enumerator);
            var gate = new Lock();
            var disposed = false;

            void Emit()
            {
                lock (gate)
                {
                    if (disposed) 
                        return;

                    try
                    {
                        observer.OnNext(_enumerator.GetOutputDevices());
                    }
                    catch (Exception ex)
                    {
                        observer.OnError(ex);
                    }
                }
            }

            notifier.Changed += Emit;

            // Estado inicial
            Emit();

            return Disposable.Create(() =>
            {
                lock (gate)
                {
                    if (disposed) 
                        return;
                    disposed = true;
                }

                notifier.Changed -= Emit;
                notifier.Dispose();
            });
        });
    }
}