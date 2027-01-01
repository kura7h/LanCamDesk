using Avalonia.Controls;
using LanCamDesk.Desktop.Services;
using LanCamDesk.Desktop.ViewModels;

namespace LanCamDesk.Desktop.Views;

public partial class MainWindow : Window
{
    private bool _shutdownStarted;
    private bool _shutdownComplete;

    public MainWindow()
    {
        InitializeComponent();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is MainWindowViewModel vm)
        {
            vm.ShowSettingsDialog = ShowSettingsDialogAsync;
        }
    }

    private async Task<SettingsDialogResult?> ShowSettingsDialogAsync(SettingsWindowViewModel dialogVm)
    {
        var dialog = new SettingsWindow { DataContext = dialogVm };
        return await dialog.ShowDialog<SettingsDialogResult?>(this);
    }

    protected override async void OnClosing(WindowClosingEventArgs e)
    {
        if (_shutdownComplete || DataContext is not MainWindowViewModel vm)
        {
            base.OnClosing(e);
            return;
        }

        // Defer closing until the stream and worker are cleanly shut down.
        e.Cancel = true;
        if (_shutdownStarted) return;
        _shutdownStarted = true;
        IsEnabled = false;

        try
        {
            await vm.ShutdownAsync();
        }
        catch (Exception ex)
        {
            AppLog.Error("Shutdown failed.", ex);
        }

        _shutdownComplete = true;
        Close();
    }
}
