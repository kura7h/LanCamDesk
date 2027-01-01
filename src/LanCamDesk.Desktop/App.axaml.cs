using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using LanCamDesk.Desktop.Services;
using LanCamDesk.Desktop.ViewModels;
using LanCamDesk.Desktop.Views;

namespace LanCamDesk.Desktop;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.ShutdownMode = ShutdownMode.OnMainWindowClose;

            var settingsStore = new SettingsStore(SettingsStore.DefaultPath);
            var cameraControl = new CameraControlService();
            var streamPlayer = new LibVlcStreamPlayer();
            var viewModel = new MainWindowViewModel(settingsStore, cameraControl, streamPlayer);

            desktop.MainWindow = new MainWindow { DataContext = viewModel };
        }

        base.OnFrameworkInitializationCompleted();
    }
}
