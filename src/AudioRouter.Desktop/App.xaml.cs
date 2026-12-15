using System.Windows;
using AudioRouter.Core.Application.Interfaces;
using AudioRouter.Core.Application.UseCases;
using AudioRouter.Desktop.ViewModel;
using AudioRouter.Desktop.Views;
using AudioRouter.Infrastructure.Windows.CoreAudio;

namespace AudioRouter.Desktop;

/// <summary>
/// Interaction logic for App.xaml
/// </summary>
public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        IAudioDeviceProvider provider = new NAudioDeviceProvider();

        var useCase = new GetOutputDevices(provider);
        var viewModel = new MainViewModel(useCase);

        var window = new MainWindow
        {
            DataContext = viewModel
        };

        window.Show();
    }
}

