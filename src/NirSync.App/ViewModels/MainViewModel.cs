using System.Collections.ObjectModel;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NirSync.Audio;
using NirSync.Core.Interfaces;
using NirSync.Core.Models;
using NirSync.Core.Services;
using NirSync.Sync;

namespace NirSync.App.ViewModels;

public sealed partial class MainViewModel : ObservableObject, IDisposable
{
    private readonly IDeviceService _deviceService;
    private readonly IAudioEngine _engine;
    private readonly IProfileStore _store;
    private readonly DriftTracker _driftTracker = new();
    private readonly DateTime _sessionStartUtc = DateTime.UtcNow;
    private AudioTelemetry? _lastTelemetry;

    public ObservableCollection<AudioDeviceInfo> RenderDevices { get; } = [];
    public ObservableCollection<AudioDeviceInfo> CaptureDevices { get; } = [];
    public ObservableCollection<PairProfile> Profiles { get; } = [];

    [ObservableProperty] private AudioDeviceInfo? _selectedCaptureDevice;
    [ObservableProperty] private AudioDeviceInfo? _selectedDeviceA;
    [ObservableProperty] private AudioDeviceInfo? _selectedDeviceB;
    [ObservableProperty] private AudioDeviceInfo? _selectedMicDevice;
    [ObservableProperty] private PairProfile? _selectedProfile;
    [ObservableProperty] private string _newProfileName = string.Empty;

    [ObservableProperty] private bool _useLoopbackCapture = true;
    [ObservableProperty] private bool _isRunning;
    [ObservableProperty] private string _statusText = "Ready — select two output devices to begin.";
    [ObservableProperty] private string _warningBanner = string.Empty;
    [ObservableProperty] private bool _hasWarning;

    // Positive => delay A; Negative => delay B
    [ObservableProperty] private double _offsetMs;
    [ObservableProperty] private double _volumeA = 100;
    [ObservableProperty] private double _volumeB = 100;
    [ObservableProperty] private bool _mutedA;
    [ObservableProperty] private bool _mutedB;
    [ObservableProperty] private double _balanceA;
    [ObservableProperty] private double _balanceB;
    [ObservableProperty] private int _bufferLatencyMs = 60;

    // Telemetry
    [ObservableProperty] private double _levelA;
    [ObservableProperty] private double _levelB;
    [ObservableProperty] private string _addedLatencyText = "60 ms";
    [ObservableProperty] private string _bufferHealthText = "Idle";
    [ObservableProperty] private string _diagnosticText = string.Empty;
    [ObservableProperty] private string _lastSyncSummary = "Not calibrated yet";

    public SyncResult? LastSyncResult { get; private set; }

    public string DelayABadge => OffsetMs > 0.05 ? $"+{OffsetMs:F1} ms" : "0.0 ms";
    public string DelayBBadge => OffsetMs < -0.05 ? $"+{-OffsetMs:F1} ms" : "0.0 ms";
    public string OffsetSummary => Math.Abs(OffsetMs) < 0.1
        ? "In sync (0.0 ms)"
        : OffsetMs > 0
            ? $"Delaying A by {OffsetMs:F1} ms"
            : $"Delaying B by {-OffsetMs:F1} ms";
    public string ToggleButtonText => IsRunning ? "Stop Sync" : "Start Sync";
    public string StatusBadgeText => IsRunning ? "● LIVE" : "● READY";
    public string MuteAButtonText => MutedA ? "Muted" : "Mute";
    public string MuteBButtonText => MutedB ? "Muted" : "Mute";
    public string LevelAText => $"{LevelA:F0}%";
    public string LevelBText => $"{LevelB:F0}%";
    public string DriftText => _driftTracker.EstimateDriftPpm() is { } ppm
        ? $"Drift: {ppm:+0.0;-0.0;0.0} ppm ({ppm * 0.06:+0.00;-0.00;0.00} ms/min)"
        : "Drift: run 2+ syncs 10s apart";

    public MainViewModel()
    {
        _deviceService = new DeviceService();
        _engine = new DualAudioEngine();
        _store = new JsonProfileStore();

        _deviceService.DevicesChanged += (_, _) =>
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(RefreshDevices);

        _engine.TelemetryUpdated += OnTelemetryUpdated;
        _engine.StatusChanged += (_, msg) =>
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => StatusText = msg);
        _engine.DeviceLost += (_, msg) =>
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
            {
                _engine.Stop();
                IsRunning = false;
                OnPropertyChanged(nameof(ToggleButtonText));
                StatusText = msg;
                ShowWarning(msg);
            });

        LoadSavedState();
        RefreshDevices();
        RefreshDiagnostics();
    }

    partial void OnOffsetMsChanged(double value)
    {
        var clamped = Math.Clamp(value, -500, 500);
        if (Math.Abs(clamped - value) > 0.001)
        {
            OffsetMs = clamped;
            return;
        }

        _engine.DelayAMs = clamped > 0 ? clamped : 0;
        _engine.DelayBMs = clamped < 0 ? -clamped : 0;
        OnPropertyChanged(nameof(DelayABadge));
        OnPropertyChanged(nameof(DelayBBadge));
        OnPropertyChanged(nameof(OffsetSummary));
        UpdateAddedLatency();
        PersistSettings();
    }

    partial void OnVolumeAChanged(double value) => _engine.VolumeA = (float)(value / 100.0);
    partial void OnVolumeBChanged(double value) => _engine.VolumeB = (float)(value / 100.0);
    partial void OnMutedAChanged(bool value)
    {
        _engine.MutedA = value;
        OnPropertyChanged(nameof(MuteAButtonText));
    }

    partial void OnMutedBChanged(bool value)
    {
        _engine.MutedB = value;
        OnPropertyChanged(nameof(MuteBButtonText));
    }
    partial void OnBalanceAChanged(double value) => _engine.BalanceA = (float)(value / 100.0);
    partial void OnBalanceBChanged(double value) => _engine.BalanceB = (float)(value / 100.0);
    partial void OnSelectedDeviceAChanged(AudioDeviceInfo? value) { EvaluateWarnings(); RefreshDiagnostics(); }
    partial void OnSelectedDeviceBChanged(AudioDeviceInfo? value) { EvaluateWarnings(); RefreshDiagnostics(); }
    partial void OnSelectedCaptureDeviceChanged(AudioDeviceInfo? value) { EvaluateWarnings(); RefreshDiagnostics(); }
    partial void OnSelectedMicDeviceChanged(AudioDeviceInfo? value) { EvaluateWarnings(); RefreshDiagnostics(); }
    partial void OnIsRunningChanged(bool value)
    {
        OnPropertyChanged(nameof(ToggleButtonText));
        OnPropertyChanged(nameof(StatusBadgeText));
    }
    partial void OnLevelAChanged(double value) => OnPropertyChanged(nameof(LevelAText));
    partial void OnLevelBChanged(double value) => OnPropertyChanged(nameof(LevelBText));

    [RelayCommand]
    public void RefreshDevices()
    {
        var prevCap = SelectedCaptureDevice?.Id;
        var prevA = SelectedDeviceA?.Id;
        var prevB = SelectedDeviceB?.Id;
        var prevMic = SelectedMicDevice?.Id;

        var renders = _deviceService.GetRenderDevices();
        var captures = _deviceService.GetCaptureDevices();

        RenderDevices.Clear();
        foreach (var d in renders) RenderDevices.Add(d);

        CaptureDevices.Clear();
        foreach (var d in captures) CaptureDevices.Add(d);

        SelectedCaptureDevice = renders.FirstOrDefault(d => d.Id == prevCap)
            ?? renders.FirstOrDefault(d => d.IsVirtualCable)
            ?? renders.FirstOrDefault(d => d.IsDefault)
            ?? renders.FirstOrDefault();

        SelectedDeviceA = renders.FirstOrDefault(d => d.Id == prevA)
            ?? renders.FirstOrDefault(d => d.IsBluetooth && !d.IsLikelyHandsFree)
            ?? renders.FirstOrDefault();

        SelectedDeviceB = renders.FirstOrDefault(d => d.Id == prevB)
            ?? renders.FirstOrDefault(d => d.Id != SelectedDeviceA?.Id && !d.IsLikelyHandsFree)
            ?? renders.FirstOrDefault(d => d.Id != SelectedDeviceA?.Id);

        SelectedMicDevice = captures.FirstOrDefault(d => d.Id == prevMic)
            ?? captures.FirstOrDefault(d => !d.IsBluetooth && !d.IsLikelyHandsFree && !d.IsVirtualCable)
            ?? captures.FirstOrDefault();

        EvaluateWarnings();
        RefreshDiagnostics();
    }

    [RelayCommand]
    public void ToggleEngine()
    {
        if (IsRunning)
        {
            _engine.Stop();
            IsRunning = false;
            LevelA = 0;
            LevelB = 0;
            BufferHealthText = "Stopped";
            RefreshDiagnostics();
            return;
        }

        if (SelectedCaptureDevice is null || SelectedDeviceA is null || SelectedDeviceB is null)
        {
            ShowWarning("Select a Capture source, Earpiece A, and Earpiece B first.");
            return;
        }

        if (SelectedDeviceA.Id == SelectedDeviceB.Id)
        {
            ShowWarning("Earpiece A and Earpiece B must be two different devices.");
            return;
        }

        try
        {
            _engine.DelayAMs = OffsetMs > 0 ? OffsetMs : 0;
            _engine.DelayBMs = OffsetMs < 0 ? -OffsetMs : 0;
            _engine.VolumeA = (float)(VolumeA / 100.0);
            _engine.VolumeB = (float)(VolumeB / 100.0);
            _engine.MutedA = MutedA;
            _engine.MutedB = MutedB;
            _engine.BalanceA = (float)(BalanceA / 100.0);
            _engine.BalanceB = (float)(BalanceB / 100.0);

            _engine.Start(
                SelectedCaptureDevice.Id,
                SelectedDeviceA.Id,
                SelectedDeviceB.Id,
                useLoopbackCapture: UseLoopbackCapture,
                bufferLatencyMs: BufferLatencyMs);

            IsRunning = true;
            EvaluateWarnings();
            PersistSettings();
        }
        catch (Exception ex)
        {
            IsRunning = false;
            StatusText = $"Failed to start: {ex.Message}";
            ShowWarning($"Could not start dual output: {ex.Message}");
        }
    }

    [RelayCommand]
    private void NudgeDelay(string deltaText)
    {
        if (double.TryParse(deltaText, out var delta))
            OffsetMs = Math.Clamp(Math.Round(OffsetMs + delta, 1), -500, 500);
    }

    [RelayCommand]
    private void ResetDelay() => OffsetMs = 0;

    [RelayCommand]
    private void ToggleMuteA() => MutedA = !MutedA;

    [RelayCommand]
    private void ToggleMuteB() => MutedB = !MutedB;

    [RelayCommand]
    private void SaveCurrentProfile()
    {
        if (SelectedDeviceA is null || SelectedDeviceB is null)
        {
            ShowWarning("Select both earpieces before saving a profile.");
            return;
        }

        var name = string.IsNullOrWhiteSpace(NewProfileName)
            ? $"{ShortName(SelectedDeviceA.Name)} + {ShortName(SelectedDeviceB.Name)}"
            : NewProfileName.Trim();

        var profile = new PairProfile
        {
            Name = name,
            DeviceAId = SelectedDeviceA.Id,
            DeviceAName = SelectedDeviceA.Name,
            DeviceBId = SelectedDeviceB.Id,
            DeviceBName = SelectedDeviceB.Name,
            DelayAMs = OffsetMs > 0 ? OffsetMs : 0,
            DelayBMs = OffsetMs < 0 ? -OffsetMs : 0,
            VolumeA = (float)(VolumeA / 100.0),
            VolumeB = (float)(VolumeB / 100.0),
            MutedA = MutedA,
            MutedB = MutedB,
            LastSyncedUtc = DateTime.UtcNow
        };

        _store.SaveProfile(profile);
        ReloadProfiles();
        SelectedProfile = Profiles.FirstOrDefault(p => p.Id == profile.Id);
        NewProfileName = string.Empty;
        StatusText = $"Saved profile '{profile.Name}'.";
    }

    [RelayCommand]
    private void LoadSelectedProfile()
    {
        if (SelectedProfile is null) return;

        var devA = RenderDevices.FirstOrDefault(d => d.Id == SelectedProfile.DeviceAId);
        var devB = RenderDevices.FirstOrDefault(d => d.Id == SelectedProfile.DeviceBId);
        if (devA is not null) SelectedDeviceA = devA;
        if (devB is not null) SelectedDeviceB = devB;

        OffsetMs = SelectedProfile.DelayAMs - SelectedProfile.DelayBMs;
        VolumeA = SelectedProfile.VolumeA * 100.0;
        VolumeB = SelectedProfile.VolumeB * 100.0;
        MutedA = SelectedProfile.MutedA;
        MutedB = SelectedProfile.MutedB;
        StatusText = $"Loaded profile '{SelectedProfile.Name}'.";
    }

    [RelayCommand]
    private void DeleteSelectedProfile()
    {
        if (SelectedProfile is null) return;
        var name = SelectedProfile.Name;
        _store.DeleteProfile(SelectedProfile.Id);
        ReloadProfiles();
        StatusText = $"Deleted profile '{name}'.";
    }

    [RelayCommand]
    private async Task TestChimesAsync()
    {
        if (SelectedDeviceA is null)
        {
            ShowWarning("Select at least Earpiece A to play a test chime.");
            return;
        }

        StatusText = "Playing test chime on Earpiece A (440 Hz)…";
        try
        {
            await CalibrationRunner.PlayTestToneAsync(SelectedDeviceA.Id, 440.0, 500);
            if (SelectedDeviceB is not null && SelectedDeviceB.Id != SelectedDeviceA.Id)
            {
                StatusText = "Playing test chime on Earpiece B (554 Hz)…";
                await Task.Delay(120);
                await CalibrationRunner.PlayTestToneAsync(SelectedDeviceB.Id, 554.37, 500);
                StatusText = "Test chimes complete — did you hear A then B cleanly?";
            }
            else
            {
                StatusText = "Earpiece A test chime played. Connect a second device for B.";
            }
        }
        catch (Exception ex)
        {
            ShowWarning($"Test chime failed: {ex.Message}");
        }
    }

    [RelayCommand]
    private void OpenSoundSettings()
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ms-settings:sound")
            {
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            ShowWarning($"Could not open Windows Sound Settings: {ex.Message}");
        }
    }

    [RelayCommand]
    private void CopyDiagnosticReport()
    {
        RefreshDiagnostics();
        System.Windows.Clipboard.SetText(DiagnosticText);
        StatusText = "Diagnostic report copied to clipboard.";
    }

    public void ApplySyncResult(SyncResult result)
    {
        LastSyncResult = result;
        if (!result.Success) return;

        var signedOffset = result.DelayAMs - result.DelayBMs;
        OffsetMs = Math.Clamp(signedOffset, -500, 500);
        LastSyncSummary = $"Skew {result.MeasuredSkewMs:F1} ms • SNR A {result.SnrADb:F0} / B {result.SnrBDb:F0} dB";
        StatusText = result.Message;

        var elapsed = (DateTime.UtcNow - _sessionStartUtc).TotalSeconds;
        _driftTracker.AddMeasurement(elapsed, signedOffset);
        OnPropertyChanged(nameof(DriftText));
        RefreshDiagnostics();
    }

    private void OnTelemetryUpdated(object? sender, AudioTelemetry t)
    {
        _lastTelemetry = t;
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            LevelA = Math.Clamp(t.PeakA * 100.0, 0, 100);
            LevelB = Math.Clamp(t.PeakB * 100.0, 0, 100);
            AddedLatencyText = $"{t.TotalAddedLatencyMs:F0} ms";
            BufferHealthText = $"Buf A {t.BufferFillPercentA:F0}% (drop {t.UnderrunsA}) • B {t.BufferFillPercentB:F0}% (drop {t.UnderrunsB})";
        });
    }

    private void EvaluateWarnings()
    {
        var warnings = new List<string>();
        if (SelectedDeviceA?.IsLikelyHandsFree == true || SelectedDeviceB?.IsLikelyHandsFree == true)
            warnings.Add("Hands-Free (HFP) output selected — pick Stereo/A2DP for clean audio.");
        if (SelectedDeviceA is not null && SelectedDeviceB is not null &&
            SelectedDeviceA.SampleRate != SelectedDeviceB.SampleRate)
            warnings.Add($"Sample rates differ ({SelectedDeviceA.SampleRate} vs {SelectedDeviceB.SampleRate} Hz) — auto-resampling active.");
        if (SelectedMicDevice is not null && (SelectedMicDevice.IsBluetooth || SelectedMicDevice.IsLikelyHandsFree))
            warnings.Add("Sync mic looks like Bluetooth — pick your laptop's built-in mic to avoid mono HFP mode.");
        if (SelectedCaptureDevice is not null && !SelectedCaptureDevice.IsVirtualCable &&
            (SelectedCaptureDevice.Id == SelectedDeviceA?.Id || SelectedCaptureDevice.Id == SelectedDeviceB?.Id))
            warnings.Add("Mirror mode active: feedback guard auto-mutes the shared output so you hear both cleanly. (For full delay on both, set Windows output to VB-Cable or Speakers.)");

        WarningBanner = string.Join("  •  ", warnings);
        HasWarning = warnings.Count > 0;
    }

    private void ShowWarning(string message)
    {
        WarningBanner = message;
        HasWarning = true;
    }

    private void UpdateAddedLatency()
    {
        AddedLatencyText = $"{BufferLatencyMs + Math.Abs(OffsetMs):F0} ms";
    }

    private void LoadSavedState()
    {
        var settings = _store.LoadSettings();
        OffsetMs = settings.LastDelayAMs - settings.LastDelayBMs;
        VolumeA = Math.Clamp(settings.LastVolumeA * 100.0, 0, 150);
        VolumeB = Math.Clamp(settings.LastVolumeB * 100.0, 0, 150);
        BufferLatencyMs = Math.Clamp(settings.BufferLatencyMs, 20, 200);
        ReloadProfiles();
    }

    private void ReloadProfiles()
    {
        Profiles.Clear();
        foreach (var p in _store.LoadProfiles())
            Profiles.Add(p);
    }

    private void PersistSettings()
    {
        _store.SaveSettings(new AppSettings
        {
            LastCaptureDeviceId = SelectedCaptureDevice?.Id,
            LastDeviceAId = SelectedDeviceA?.Id,
            LastDeviceBId = SelectedDeviceB?.Id,
            LastMicDeviceId = SelectedMicDevice?.Id,
            LastDelayAMs = OffsetMs > 0 ? OffsetMs : 0,
            LastDelayBMs = OffsetMs < 0 ? -OffsetMs : 0,
            LastVolumeA = (float)(VolumeA / 100.0),
            LastVolumeB = (float)(VolumeB / 100.0),
            BufferLatencyMs = BufferLatencyMs
        });
    }

    private void RefreshDiagnostics()
    {
        DiagnosticText = DiagnosticReportBuilder.Build(
            SelectedCaptureDevice,
            SelectedDeviceA,
            SelectedDeviceB,
            SelectedMicDevice,
            LastSyncResult,
            _lastTelemetry,
            _driftTracker.EstimateDriftPpm());
    }

    private static string ShortName(string full)
    {
        var idx = full.IndexOf('(');
        var trimmed = idx > 0 ? full[..idx].Trim() : full.Trim();
        return trimmed.Length > 18 ? trimmed[..18] : trimmed;
    }

    public void Dispose()
    {
        _engine.Dispose();
        _deviceService.Dispose();
    }
}
