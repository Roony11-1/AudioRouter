
using AudioRouter.Core.Application.Interfaces;
using NAudio.CoreAudioApi;

namespace AudioRouter.Infrastructure.Windows.CoreAudio;

public sealed class NAudioDeviceMonitor(MMDeviceNotificationClient notificationClient) : IAudioDeviceMonitor
{
    public event EventHandler? DevicesChanged;
    private readonly MMDeviceNotificationClient _notificationClient = notificationClient;

    private bool _started;

    public void Start()
    {
        if (_started)
            return;

        _notificationClient.DeviceAdded += OnDeviceChanged;
        _notificationClient.DeviceRemoved += OnDeviceChanged;
        _notificationClient.DeviceStateChanged += OnDeviceChanged;

        _started = true;
    }

    private void OnDeviceChanged(object? sender, EventArgs e)
    {
        DevicesChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose()
    {
        if (!_started)
            return;

        _notificationClient.DeviceAdded -= OnDeviceChanged;
        _notificationClient.DeviceRemoved -= OnDeviceChanged;
        _notificationClient.DeviceStateChanged -= OnDeviceChanged;

        _notificationClient.Dispose();

        _started = false;
    }
}