using System.Windows;
using NirSync.App.ViewModels;
using NirSync.Audio;
using NirSync.Core.Models;

namespace NirSync.App.Views;

public partial class SyncWizardWindow : Window
{
    private readonly MainViewModel _mainVm;
    private CancellationTokenSource? _cts;
    private bool _running;

    public SyncWizardWindow(MainViewModel mainVm)
    {
        InitializeComponent();
        Services.GlassWindow.Attach(this);
        _mainVm = mainVm;

        MicCombo.ItemsSource = _mainVm.CaptureDevices;
        MicCombo.SelectedItem = _mainVm.SelectedMicDevice;
        MicCombo.SelectionChanged += (_, _) => UpdateMicWarning();
        UpdateMicWarning();

        var count = _mainVm.ActiveDeviceCount;
        StatusDetail.Text = count == 2
            ? "Keep the room quiet and hold Earpiece A next to the microphone. You'll be told when to switch to Earpiece B."
            : $"Keep the room quiet and hold each of your {count} earpieces (A → {(count == 3 ? "C" : "D")}) close to the microphone when prompted.";
    }

    private void UpdateMicWarning()
    {
        if (MicCombo.SelectedItem is AudioDeviceInfo mic && (mic.IsBluetooth || mic.IsLikelyHandsFree))
        {
            MicWarning.Text = "This is a Bluetooth microphone. Using it drops your earpieces to call quality, so pick your laptop's built-in one.";
            MicWarning.Visibility = Visibility.Visible;
        }
        else
        {
            MicWarning.Visibility = Visibility.Collapsed;
        }
    }

    private async void OnStartClick(object sender, RoutedEventArgs e)
    {
        if (_running)
        {
            _cts?.Cancel();
            return;
        }

        var activeDevices = _mainVm.GetActiveDevices();
        if (activeDevices.Any(d => d is null) || MicCombo.SelectedItem is not AudioDeviceInfo mic)
        {
            ShowResult("Choose a device for every active slot and a microphone first.", "WarningBrush");
            return;
        }

        var deviceIds = activeDevices.Select(d => d!.Id).ToList();
        var totalSteps = deviceIds.Count + 1;
        string[] labels = ["A", "B", "C", "D"];

        _mainVm.SelectedMicDevice = mic;
        _running = true;
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        StartBtn.Content = "Stop";
        ResultBanner.Visibility = Visibility.Collapsed;
        CancelBtn.IsEnabled = false;
        MicCombo.IsEnabled = false;

        var wasRunning = false;
        try
        {
            await _mainVm.EngineSwitch;
            wasRunning = _mainVm.IsRunning;
            if (wasRunning)
                await _mainVm.ToggleEngineCommand.ExecuteAsync(null);

            var runner = new CalibrationRunner();
            var progress = new Progress<CalibrationProgress>(p =>
            {
                StageLabel.Text = p.Stage switch
                {
                    CalibrationStage.MeasuringNoise => $"Step 1 of {totalSteps}: listening to the room",
                    CalibrationStage.MeasuringDevice => p.DeviceIndex >= 0 && p.DeviceIndex < labels.Length
                        ? $"Step {p.DeviceIndex + 2} of {totalSteps}: Earpiece {labels[p.DeviceIndex]}"
                        : "Measuring earpiece…",
                    CalibrationStage.Computing => "Working out the delays",
                    CalibrationStage.Completed => "All in sync",
                    CalibrationStage.Failed => "That didn't work",
                    _ => "Calibrating…"
                };
                StatusDetail.Text = p.Message;
                SyncProgress.Value = p.ProgressFraction * 100.0;
                MetricsText.Text = $"Room noise {p.AmbientNoiseDb:F1} dBFS" +
                    (p.LastSnrDb > 0 ? $", signal {p.LastSnrDb:F1} dB" : string.Empty);
            });

            var result = await Task.Run(() => runner.RunMultiCalibrationAsync(
                deviceIds,
                mic.Id,
                trialsPerDevice: 4,
                progress: progress,
                cancellationToken: token));

            if (result.Success)
            {
                _mainVm.ApplyMultiSyncResult(result);
                var lines = result.Measurements
                    .Select(m => $"{m.Label}: {m.ArrivalMs:F1} ms → +{m.DelayMs:F1} ms (SNR {m.SnrDb:F1} dB)");
                ShowResult($"{result.Message}\n{string.Join("  |  ", lines)}", "SuccessBrush");
            }
            else
            {
                ShowResult(result.Message, "WarningBrush");
            }
        }
        catch (OperationCanceledException)
        {
            StageLabel.Text = "Cancelled";
        }
        catch (Exception ex)
        {
            StageLabel.Text = "Error";
            ShowResult(ex.Message, "DangerBrush");
        }
        finally
        {
            if (wasRunning && !_mainVm.IsRunning)
                await _mainVm.ToggleEngineCommand.ExecuteAsync(null);

            _running = false;
            _cts?.Dispose();
            _cts = null;
            StartBtn.Content = "Run Again";
            CancelBtn.IsEnabled = true;
            MicCombo.IsEnabled = true;
        }
    }

    private void ShowResult(string message, string brushKey)
    {
        ResultBanner.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, brushKey);
        ResultBanner.Text = message;
        ResultBanner.Visibility = Visibility.Visible;
    }

    private void OnCloseClick(object sender, RoutedEventArgs e)
    {
        _cts?.Cancel();
        Close();
    }
}
