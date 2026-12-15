namespace AudioRouter.Core.Application.Interfaces;

public interface IAudioDeviceMonitor : IDisposable
{
    event EventHandler? DevicesChanged;

    void Start();
}