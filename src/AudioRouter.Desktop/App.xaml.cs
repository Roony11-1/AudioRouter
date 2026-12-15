using System.Windows;
using AudioRouter.Core.Application.Interfaces;
using AudioRouter.Core.Application.UseCases;
using AudioRouter.Desktop.ViewModel;
using AudioRouter.Desktop.Views;
using AudioRouter.Infrastructure.Windows.CoreAudio;
using NAudio.CoreAudioApi;

namespace AudioRouter.Desktop;

/// <summary>
/// Interaction logic for App.xaml
/// </summary>
public partial class App : Application
{
    private MMDeviceEnumerator? _enumerator;
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var _enumerator = new MMDeviceEnumerator();
        var notificationClient = _enumerator.CreateNotificationClient();

        IAudioDeviceProvider provider = new NAudioDeviceProvider(_enumerator);
        IAudioDeviceMonitor monitor = new NAudioDeviceMonitor(notificationClient);

        var useCase = new GetOutputDevices(provider);
        var viewModel = new MainViewModel(useCase, monitor);

        var window = new MainWindow
        {
            DataContext = viewModel
        };

        window.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _enumerator?.Dispose();

        base.OnExit(e);
    }
}

