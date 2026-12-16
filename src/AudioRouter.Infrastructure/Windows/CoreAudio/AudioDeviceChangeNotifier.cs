using NAudio.CoreAudioApi;

namespace AudioRouter.Infrastructure.Windows.CoreAudio;

internal sealed class AudioDeviceChangeNotifier : IDisposable
{
    private readonly MMDeviceNotificationClient _client;
    private readonly DataFlow _flow;
    private readonly Lock _gate = new();
    private bool _disposed;

    public event Action? Changed;

    public AudioDeviceChangeNotifier(MMDeviceEnumerator enumerator, DataFlow flow)
    {
        _flow = flow;
        _client = enumerator.CreateNotificationClient();
        _client.DeviceAdded += OnDeviceChanged;
        _client.DeviceRemoved += OnDeviceChanged;
        _client.DeviceStateChanged += OnDeviceChanged;
        _client.DefaultDeviceChanged += OnDefaultDeviceChanged;
    }

    private void OnDeviceChanged(object? sender, EventArgs e) => Raise();

    private void OnDefaultDeviceChanged(object? sender, DefaultDeviceChangedEventArgs e)
    {
        if (e.Flow == _flow)
            Raise();
    }

    private void Raise()
    {
        Action? handler;
        lock (_gate)
        {
            if (_disposed) return;
            handler = Changed;
        }

        handler?.Invoke();
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
        }

        _client.DeviceAdded -= OnDeviceChanged;
        _client.DeviceRemoved -= OnDeviceChanged;
        _client.DeviceStateChanged -= OnDeviceChanged;
        _client.DefaultDeviceChanged -= OnDefaultDeviceChanged;

        _client.Dispose();
    }
}