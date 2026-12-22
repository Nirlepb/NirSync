using System.Windows;
using System.Windows.Media;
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
        _mainVm = mainVm;

        MicCombo.ItemsSource = _mainVm.CaptureDevices;
        MicCombo.SelectedItem = _mainVm.SelectedMicDevice;
        MicCombo.SelectionChanged += (_, _) => UpdateMicWarning();
        UpdateMicWarning();
    }

    private void UpdateMicWarning()
    {
        if (MicCombo.SelectedItem is AudioDeviceInfo mic && (mic.IsBluetooth || mic.IsLikelyHandsFree))
        {
            MicWarning.Text = "Warning: Bluetooth/HFP mic selected! Opening it drops stereo headphones to mono call mode. Pick your built-in laptop mic instead.";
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

        if (_mainVm.SelectedDeviceA is null || _mainVm.SelectedDeviceB is null || MicCombo.SelectedItem is not AudioDeviceInfo mic)
        {
            ResultBanner.Text = "Please select Earpiece A, Earpiece B, and a microphone.";
            return;
        }

        _mainVm.SelectedMicDevice = mic;
        _running = true;
        _cts = new CancellationTokenSource();
        StartBtn.Content = "Stop";
        CancelBtn.IsEnabled = false;
        MicCombo.IsEnabled = false;

        // Pause dual engine briefly if active so chirps play cleanly without system audio
        var wasRunning = _mainVm.IsRunning;
        if (wasRunning)
            _mainVm.ToggleEngineCommand.Execute(null);

        try
        {
            var runner = new CalibrationRunner();
            var progress = new Progress<CalibrationProgress>(p =>
            {
                StageLabel.Text = p.Stage switch
                {
                    CalibrationStage.MeasuringNoise => "Step 1/3 — Noise Floor Check",
                    CalibrationStage.MeasuringDeviceA => "Step 2/3 — Measuring Earpiece A",
                    CalibrationStage.MeasuringDeviceB => "Step 3/3 — Measuring Earpiece B",
                    CalibrationStage.Computing => "Computing exact alignment…",
                    CalibrationStage.Completed => "Calibration Complete!",
                    CalibrationStage.Failed => "Calibration Needs Retry",
                    _ => "Calibrating…"
                };
                StatusDetail.Text = p.Message;
                SyncProgress.Value = p.ProgressFraction * 100.0;
                MetricsText.Text = $"Noise floor: {p.AmbientNoiseDb:F1} dBFS" +
                    (p.LastSnrDb > 0 ? $"  •  Last chirp SNR: {p.LastSnrDb:F1} dB" : string.Empty);
            });

            var result = await runner.RunCalibrationAsync(
                _mainVm.SelectedDeviceA.Id,
                _mainVm.SelectedDeviceB.Id,
                mic.Id,
                trialsPerDevice: 4,
                progress: progress,
                cancellationToken: _cts.Token);

            if (result.Success)
            {
                _mainVm.ApplySyncResult(result);
                ResultBanner.Foreground = (System.Windows.Media.Brush)FindResource("SuccessBrush");
                ResultBanner.Text =
                    $"{result.Message}\n" +
                    $"Arrival A: {result.ArrivalAMs:F1} ms (SNR {result.SnrADb:F1} dB, {result.ValidTrialsA} trials)  |  " +
                    $"Arrival B: {result.ArrivalBMs:F1} ms (SNR {result.SnrBDb:F1} dB, {result.ValidTrialsB} trials)";
            }
            else
            {
                ResultBanner.Foreground = (System.Windows.Media.Brush)FindResource("WarningBrush");
                ResultBanner.Text = result.Message;
            }
        }
        catch (OperationCanceledException)
        {
            StageLabel.Text = "Cancelled";
            ResultBanner.Text = "Calibration cancelled.";
        }
        catch (Exception ex)
        {
            StageLabel.Text = "Error";
            ResultBanner.Foreground = (System.Windows.Media.Brush)FindResource("DangerBrush");
            ResultBanner.Text = ex.Message;
        }
        finally
        {
            if (wasRunning && !_mainVm.IsRunning)
                _mainVm.ToggleEngineCommand.Execute(null);

            _running = false;
            _cts?.Dispose();
            _cts = null;
            StartBtn.Content = "Run Again";
            CancelBtn.IsEnabled = true;
            MicCombo.IsEnabled = true;
        }
    }

    private void OnCloseClick(object sender, RoutedEventArgs e)
    {
        _cts?.Cancel();
        Close();
    }
}
