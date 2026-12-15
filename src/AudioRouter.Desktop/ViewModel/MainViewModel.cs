using System.Collections.ObjectModel;
using AudioRouter.Core.Application.UseCases;
using AudioRouter.Core.Domain.Models;

namespace AudioRouter.Desktop.ViewModel;

public sealed class MainViewModel
{
    private readonly GetOutputDevices _getOutputDevices;

    public ObservableCollection<AudioDevice> Devices { get; }

    public MainViewModel(GetOutputDevices getOutputDevices)
    {
        _getOutputDevices = getOutputDevices;

        Devices = new ObservableCollection<AudioDevice>(_getOutputDevices.Execute());
    }
}