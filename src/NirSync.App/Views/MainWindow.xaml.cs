using System.ComponentModel;
using System.Windows;
using NirSync.App.Services;
using NirSync.App.ViewModels;

namespace NirSync.App.Views;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;
    private readonly TrayService _tray;
    private bool _forceExit;

    public MainWindow()
    {
        InitializeComponent();
        _viewModel = new MainViewModel();
        DataContext = _viewModel;

        _tray = new TrayService(
            this,
            toggleEngine: () => Dispatcher.Invoke(() => _viewModel.ToggleEngineCommand.Execute(null)),
            exitApp: () =>
            {
                _forceExit = true;
                Dispatcher.Invoke(Close);
            });
    }

    private void OnOpenSyncWizardClick(object sender, RoutedEventArgs e)
    {
        if (_viewModel.SelectedDeviceA is null || _viewModel.SelectedDeviceB is null)
        {
            System.Windows.MessageBox.Show(
                "Please select both Earpiece A and Earpiece B before running auto-sync.",
                "NirSync Auto-Sync",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        var wizard = new SyncWizardWindow(_viewModel) { Owner = this };
        wizard.ShowDialog();
    }

    private void OnOpenGuideClick(object sender, RoutedEventArgs e)
    {
        var guide = new QuickGuideWindow { Owner = this };
        guide.ShowDialog();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_forceExit && _viewModel.IsRunning)
        {
            e.Cancel = true;
            Hide();
            _tray.ShowBalloon("NirSync still syncing", "Double-click the tray icon to reopen or Exit.");
            return;
        }

        _tray.Dispose();
        _viewModel.Dispose();
        base.OnClosing(e);
    }
}
