using System.Windows;
using AudioRouter.Core.Application.Interfaces;
using AudioRouter.Core.Application.UseCases;
using AudioRouter.Desktop.ViewModel;
using AudioRouter.Desktop.Views;
using AudioRouter.Infrastructure.Windows.CoreAudio;
using NAudio.CoreAudioApi;

namespace AudioRouter.Desktop;

public partial class App : Application
{
    private readonly List<IDisposable> _disposables = [];
    private MainViewModel? _viewModel;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var enumerator = new MMDeviceEnumerator();

        IAudioDeviceProvider provider = new NAudioDeviceProvider(enumerator);
        var getOutput = new GetOutputDevices(provider);
        var getInput = new GetInputDevices(provider);
        var router = new WindowsAudioOutputRouter(enumerator);
        var routeOutput = new RouteProcessOutput(router);
        _viewModel = new MainViewModel(getOutput, getInput, routeOutput, router);
        _disposables.Add(_viewModel);
        _disposables.Add(router);

        var window = new MainWindow
        {
            DataContext = _viewModel
        };

        window.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        // Liberar en orden inverso
        for (var i = _disposables.Count - 1; i >= 0; i--)
            _disposables[i].Dispose();

        _viewModel = null;

        base.OnExit(e);
    }
}