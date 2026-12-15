using System.Collections.ObjectModel;
using System.Windows;
using AudioRouter.Core.Application.Interfaces;
using AudioRouter.Core.Application.UseCases;
using AudioRouter.Core.Domain.Models;

namespace AudioRouter.Desktop.ViewModel;

public sealed class MainViewModel : IDisposable
{
    private readonly GetOutputDevices _getOutputDevices;
    private readonly IAudioDeviceMonitor _deviceMonitor;

    public ObservableCollection<AudioDevice> Devices { get; }

    public MainViewModel(
        GetOutputDevices getOutputDevices,
        IAudioDeviceMonitor deviceMonitor)
    {
        _getOutputDevices = getOutputDevices;
        _deviceMonitor = deviceMonitor;

        Devices = new ObservableCollection<AudioDevice>(
            _getOutputDevices.Execute()
        );

        _deviceMonitor.DevicesChanged += OnDevicesChanged;
        _deviceMonitor.Start();
    }

    private void OnDevicesChanged(object? sender, EventArgs e)
    {
        Application.Current.Dispatcher.Invoke(RefreshDevices);
    }

    private void RefreshDevices()
    {
        var devices = _getOutputDevices.Execute();

        Devices.Clear();

        foreach (var device in devices)
            Devices.Add(device);
    }

    public void Dispose()
    {
        _deviceMonitor.DevicesChanged -= OnDevicesChanged;
        _deviceMonitor.Dispose();
    }
}