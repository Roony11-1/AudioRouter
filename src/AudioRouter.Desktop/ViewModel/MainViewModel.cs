using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Reactive.Linq;
using AudioRouter.Core.Application.UseCases;
using AudioRouter.Core.Domain.Models;

namespace AudioRouter.Desktop.ViewModel;

public sealed class MainViewModel : IDisposable
{
    private readonly IDisposable _subscription;

    public ObservableCollection<AudioDevice> Devices { get; } = [];

    public MainViewModel(GetOutputDevices getOutputDevices)
    {
        _subscription = getOutputDevices
            .Execute()
            .ObserveOnDispatcher()
            .Subscribe(
                ReplaceDevices,
                ex => Debug.WriteLine(ex));
    }

    private void ReplaceDevices(IReadOnlyList<AudioDevice> devices)
    {
        Devices.Clear();
        
        foreach (var device in devices)
            Devices.Add(device);
    }

    public void Dispose() => _subscription.Dispose();
}