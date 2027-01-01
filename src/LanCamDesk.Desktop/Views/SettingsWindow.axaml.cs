using Avalonia.Controls;
using LanCamDesk.Desktop.ViewModels;

namespace LanCamDesk.Desktop.Views;

public partial class SettingsWindow : Window
{
    private SettingsWindowViewModel? _viewModel;

    public SettingsWindow()
    {
        InitializeComponent();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_viewModel is not null) _viewModel.CloseRequested -= OnCloseRequested;
        _viewModel = DataContext as SettingsWindowViewModel;
        if (_viewModel is not null) _viewModel.CloseRequested += OnCloseRequested;
    }

    private void OnCloseRequested(object? sender, SettingsDialogResult? result) => Close(result);

    protected override void OnClosed(EventArgs e)
    {
        if (_viewModel is not null)
        {
            _viewModel.CloseRequested -= OnCloseRequested;
            _viewModel.CancelPendingTest();
        }
        base.OnClosed(e);
    }
}
