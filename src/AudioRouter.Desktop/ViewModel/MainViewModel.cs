using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Reactive.Linq;
using AudioRouter.Core.Application.UseCases;
using AudioRouter.Core.Domain.Models;

namespace AudioRouter.Desktop.ViewModel;

public sealed class MainViewModel : IDisposable
{
    private readonly IDisposable _outputSubscription;
    private readonly IDisposable _inputSubscription;

    public ObservableCollection<AudioOutputDevice> OutputDevices { get; } = [];
    public ObservableCollection<AudioInputDevice> InputDevices { get; } = [];

    public MainViewModel(
        GetOutputDevices getOutputDevices,
        GetInputDevices getInputDevices)
    {
        _outputSubscription = getOutputDevices
            .Execute()
            .ObserveOnDispatcher()
            .Subscribe(ReplaceOutputDevices, ex => Debug.WriteLine(ex));

        _inputSubscription = getInputDevices
            .Execute()
            .ObserveOnDispatcher()
            .Subscribe(ReplaceInputDevices, ex => Debug.WriteLine(ex));
    }

    private void ReplaceOutputDevices(IReadOnlyList<AudioOutputDevice> devices)
    {
        OutputDevices.Clear();
        foreach (var device in devices)
            OutputDevices.Add(device);
    }

    private void ReplaceInputDevices(IReadOnlyList<AudioInputDevice> devices)
    {
        InputDevices.Clear();
        foreach (var device in devices)
            InputDevices.Add(device);
    }

    public void Dispose()
    {
        _outputSubscription.Dispose();
        _inputSubscription.Dispose();
    }
}