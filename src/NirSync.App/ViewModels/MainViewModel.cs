using System.Collections.ObjectModel;
using System.Windows.Threading;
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
    private const int MinDevices = 2;
    private const int MaxDevices = 4;
    private static readonly string[] SlotLabels = ["A", "B", "C", "D"];
    private static readonly string[] AccentKeys = ["EarABrush", "EarBBrush", "EarCBrush", "EarDBrush"];
    private static readonly string[] FillKeys = ["EarAFillBrush", "EarBFillBrush", "EarCFillBrush", "EarDFillBrush"];

    private readonly IDeviceService _deviceService;
    private readonly IAudioEngine _engine;
    private readonly IProfileStore _store;
    private readonly DriftTracker _driftTracker = new();
    private readonly DispatcherTimer _saveTimer = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private readonly DateTime _sessionStartUtc = DateTime.UtcNow;
    private readonly CoalescingRunner _refresh;
    private static readonly TimeSpan EngineCloseTimeout = TimeSpan.FromSeconds(3);
    private Task _engineSwitch = Task.CompletedTask;
    private AudioTelemetry? _lastTelemetry;

    // What the user picked. Kept apart from the current selection, which falls back while unplugged.
    private string? _wantedCaptureId;
    private string? _wantedMicId;
    private readonly string?[] _wantedSlotIds = new string?[MaxDevices];
    private readonly OutputSlotConfig[] _savedSlotConfigs =
    [
        new() { Label = "A" },
        new() { Label = "B" },
        new() { Label = "C" },
        new() { Label = "D" }
    ];
    private bool _selectingAutomatically = true;

    public ObservableCollection<AudioDeviceInfo> RenderDevices { get; } = [];
    public ObservableCollection<AudioDeviceInfo> CaptureDevices { get; } = [];
    public ObservableCollection<PairProfile> Profiles { get; } = [];
    public ObservableCollection<EarpieceSlotViewModel> ExtraSlots { get; } = [];

    [ObservableProperty] private AudioDeviceInfo? _selectedCaptureDevice;
    [ObservableProperty] private AudioDeviceInfo? _selectedDeviceA;
    [ObservableProperty] private AudioDeviceInfo? _selectedDeviceB;
    [ObservableProperty] private AudioDeviceInfo? _selectedMicDevice;
    [ObservableProperty] private string _newProfileName = string.Empty;

    [ObservableProperty] private bool _useLoopbackCapture = true;
    [ObservableProperty] private bool _isRunning;
    [ObservableProperty] private string _statusText = "Ready";
    [ObservableProperty] private string _warningBanner = string.Empty;
    [ObservableProperty] private bool _hasWarning;
    [ObservableProperty] private string _warningActionText = string.Empty;
    [ObservableProperty] private bool _hasWarningAction;
    private Action? _warningAction;

    // Dynamic device count (2, 3, or 4)
    [ObservableProperty] private int _activeDeviceCount = 2;

    // 2-device classic offset (positive => delay A; negative => delay B)
    [ObservableProperty] private double _offsetMs;
    [ObservableProperty] private double _volumeA = 100;
    [ObservableProperty] private double _volumeB = 100;
    [ObservableProperty] private bool _mutedA;
    [ObservableProperty] private bool _mutedB;
    [ObservableProperty] private double _balanceA;
    [ObservableProperty] private double _balanceB;
    [ObservableProperty] private int _bufferLatencyMs = 60;
    [ObservableProperty] private bool _playOpeningAnimation = true;

    // Telemetry
    [ObservableProperty] private double _levelA;
    [ObservableProperty] private double _levelB;
    [ObservableProperty] private string _addedLatencyText = "60 ms";
    [ObservableProperty] private string _bufferHealthText = "Not running";
    [ObservableProperty] private string _diagnosticText = string.Empty;
    [ObservableProperty] private string _lastSyncSummary = "Not calibrated yet";

    // Multi-device direct slot proxies (for clean XAML binding in 3/4 mode)
    public double DelayAMs
    {
        get => OffsetMs > 0 ? OffsetMs : _savedSlotConfigs[0].DelayMs;
        set
        {
            var clamped = Math.Clamp(value, 0, 500);
            _savedSlotConfigs[0].DelayMs = clamped;
            if (IsMultiMode) _engine.SetDelay(0, clamped);
            OnPropertyChanged();
            OnPropertyChanged(nameof(DelayAText));
            OnPropertyChanged(nameof(HasAnyDelay));
            UpdateAddedLatency();
            QueueSave();
        }
    }

    public double DelayBMs
    {
        get => OffsetMs < 0 ? -OffsetMs : _savedSlotConfigs[1].DelayMs;
        set
        {
            var clamped = Math.Clamp(value, 0, 500);
            _savedSlotConfigs[1].DelayMs = clamped;
            if (IsMultiMode) _engine.SetDelay(1, clamped);
            OnPropertyChanged();
            OnPropertyChanged(nameof(DelayBText));
            OnPropertyChanged(nameof(HasAnyDelay));
            UpdateAddedLatency();
            QueueSave();
        }
    }

    public string DelayAText => DelayAMs < 0.05 ? "0.0 ms" : $"+{DelayAMs:F1} ms";
    public string DelayBText => DelayBMs < 0.05 ? "0.0 ms" : $"+{DelayBMs:F1} ms";

    public SyncResult? LastSyncResult { get; private set; }
    public MultiSyncResult? LastMultiSyncResult { get; private set; }

    public bool IsStarting { get; private set; }
    public Task EngineSwitch => _engineSwitch;

    public bool IsDualMode => ActiveDeviceCount == 2;
    public bool IsMultiMode => ActiveDeviceCount > 2;
    public bool IsCount2 => ActiveDeviceCount == 2;
    public bool IsCount3 => ActiveDeviceCount == 3;
    public bool IsCount4 => ActiveDeviceCount == 4;
    public int MultiColumns => ActiveDeviceCount == 4 ? 2 : 3;
    public bool HasOffset => Math.Abs(OffsetMs) >= 0.05;
    public bool HasAnyDelay => IsDualMode
        ? HasOffset
        : _savedSlotConfigs[0].DelayMs >= 0.05 || _savedSlotConfigs[1].DelayMs >= 0.05 || ExtraSlots.Any(s => s.DelayMs >= 0.05);
    public bool HasNoProfiles => Profiles.Count == 0;
    public string OffsetMagnitude => Math.Abs(OffsetMs).ToString("F1");
    public string OffsetSummary => !HasOffset
        ? "Both earpieces play at the same time"
        : OffsetMs > 0
            ? "Earpiece A plays later"
            : "Earpiece B plays later";
    public string ToggleButtonText => IsRunning ? "Stop Sync" : "Start Sync";
    public string MultiSyncSummary => $"Syncing {ActiveDeviceCount} earpieces — adjust each delay slider or run Auto-Sync";
    public string DriftText => _driftTracker.EstimateDriftPpm() is { } ppm
        ? $"{ppm:+0.0;-0.0;0.0} ppm ({ppm * 0.06:+0.00;-0.00;0.00} ms/min)"
        : "Run Auto-Sync twice, 10 seconds apart";

    public MainViewModel()
    {
        _deviceService = new DeviceService();
        _engine = new DualAudioEngine();
        _store = new JsonProfileStore();
        _refresh = new CoalescingRunner(LoadDevicesAsync);

        _deviceService.DevicesChanged += (_, _) =>
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => _ = RefreshDevicesAsync());

        _engine.TelemetryUpdated += OnTelemetryUpdated;
        _engine.StatusChanged += (_, msg) =>
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => StatusText = msg);
        _engine.DeviceLost += (_, msg) =>
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => _ = HandleDeviceLostAsync(msg));

        _saveTimer.Tick += (_, _) => SaveNow();
        LoadSavedState();
        RebuildExtraSlots();
        RefreshDiagnostics();
        _ = RefreshDevicesAsync();
    }

    public IReadOnlyList<AudioDeviceInfo?> GetActiveDevices()
    {
        var list = new List<AudioDeviceInfo?>(ActiveDeviceCount) { SelectedDeviceA, SelectedDeviceB };
        foreach (var slot in ExtraSlots)
            list.Add(slot.SelectedDevice);
        return list;
    }

    public IReadOnlyList<double> GetActiveDelays()
    {
        if (IsDualMode)
            return [OffsetMs > 0 ? OffsetMs : 0, OffsetMs < 0 ? -OffsetMs : 0];

        var list = new List<double>(ActiveDeviceCount) { _savedSlotConfigs[0].DelayMs, _savedSlotConfigs[1].DelayMs };
        foreach (var slot in ExtraSlots)
            list.Add(slot.DelayMs);
        return list;
    }

    partial void OnActiveDeviceCountChanged(int value)
    {
        var clamped = Math.Clamp(value, MinDevices, MaxDevices);
        if (clamped != value)
        {
            ActiveDeviceCount = clamped;
            return;
        }

        OnPropertyChanged(nameof(IsDualMode));
        OnPropertyChanged(nameof(IsMultiMode));
        OnPropertyChanged(nameof(IsCount2));
        OnPropertyChanged(nameof(IsCount3));
        OnPropertyChanged(nameof(IsCount4));
        OnPropertyChanged(nameof(MultiColumns));
        OnPropertyChanged(nameof(MultiSyncSummary));
        OnPropertyChanged(nameof(HasAnyDelay));
    }

    [RelayCommand]
    private async Task SetDeviceCountAsync(string countText)
    {
        if (!int.TryParse(countText, out var targetCount)) return;
        await ChangeDeviceCountAsync(Math.Clamp(targetCount, MinDevices, MaxDevices));
    }

    public async Task ChangeDeviceCountAsync(int targetCount)
    {
        targetCount = Math.Clamp(targetCount, MinDevices, MaxDevices);
        var prevCount = ActiveDeviceCount;
        if (targetCount == prevCount) return;

        // Snapshot current A/B delays when entering multi mode
        if (prevCount == 2 && targetCount > 2)
        {
            _savedSlotConfigs[0].DelayMs = OffsetMs > 0 ? OffsetMs : 0;
            _savedSlotConfigs[1].DelayMs = OffsetMs < 0 ? -OffsetMs : 0;
            OnPropertyChanged(nameof(DelayAMs));
            OnPropertyChanged(nameof(DelayBMs));
            OnPropertyChanged(nameof(DelayAText));
            OnPropertyChanged(nameof(DelayBText));
        }
        else if (prevCount > 2 && targetCount == 2)
        {
            OffsetMs = Math.Clamp(_savedSlotConfigs[0].DelayMs - _savedSlotConfigs[1].DelayMs, -500, 500);
        }

        ActiveDeviceCount = targetCount;
        RebuildExtraSlots();

        // Assign unique devices to newly added slots
        var assigned = EarpiecePicker.PickMany(RenderDevices, GetWantedSlotIds(), ActiveDeviceCount);
        _selectingAutomatically = true;
        try
        {
            for (var i = 0; i < ExtraSlots.Count; i++)
                ExtraSlots[i].SetDeviceSilently(assigned[i + 2]);
        }
        finally
        {
            _selectingAutomatically = false;
        }

        // Hot-add or hot-remove inside the live engine without dropping existing listeners!
        if (IsRunning)
        {
            try
            {
                if (targetCount > prevCount)
                {
                    for (var i = prevCount; i < targetCount; i++)
                    {
                        var slot = ExtraSlots[i - 2];
                        if (slot.SelectedDevice is not { } dev) continue;
                        await Task.Run(() => _engine.AddOutput(
                            dev.Id,
                            slot.DelayMs,
                            (float)(slot.Volume / 100.0),
                            slot.IsMuted,
                            (float)(slot.Balance / 100.0)));
                    }
                }
                else
                {
                    for (var i = prevCount - 1; i >= targetCount; i--)
                    {
                        var idx = i;
                        await Task.Run(() => _engine.RemoveOutput(idx));
                    }
                }
            }
            catch (Exception ex)
            {
                ShowWarning($"Could not update live outputs: {ex.Message}");
            }
        }

        EvaluateWarnings();
        UpdateAddedLatency();
        RefreshDiagnostics();
        QueueSave();
    }

    private void RebuildExtraSlots()
    {
        var needed = Math.Max(0, ActiveDeviceCount - 2);
        // Save existing values before resizing
        foreach (var existing in ExtraSlots)
        {
            if (existing.Index < MaxDevices)
                _savedSlotConfigs[existing.Index] = existing.ToConfig();
        }

        while (ExtraSlots.Count > needed)
            ExtraSlots.RemoveAt(ExtraSlots.Count - 1);

        while (ExtraSlots.Count < needed)
        {
            var idx = ExtraSlots.Count + 2;
            var vm = new EarpieceSlotViewModel(
                index: idx,
                label: SlotLabels[idx],
                accentKey: AccentKeys[idx],
                volumeFillKey: FillKeys[idx],
                canRemove: true,
                onChanged: OnExtraSlotChanged,
                onDeviceSelected: OnExtraSlotDeviceSelected,
                onRemove: slot => _ = ChangeDeviceCountAsync(Math.Max(MinDevices, slot.Index)));
            vm.ApplyConfig(_savedSlotConfigs[idx]);
            ExtraSlots.Add(vm);
        }
    }

    private void OnExtraSlotChanged(EarpieceSlotViewModel slot)
    {
        _savedSlotConfigs[slot.Index] = slot.ToConfig();
        _engine.SetDelay(slot.Index, slot.DelayMs);
        _engine.SetVolume(slot.Index, (float)(slot.Volume / 100.0));
        _engine.SetMuted(slot.Index, slot.IsMuted);
        _engine.SetBalance(slot.Index, (float)(slot.Balance / 100.0));
        OnPropertyChanged(nameof(HasAnyDelay));
        UpdateAddedLatency();
        QueueSave();
    }

    private void OnExtraSlotDeviceSelected(EarpieceSlotViewModel slot)
    {
        if (_selectingAutomatically) return;
        if (slot.SelectedDevice is not null)
        {
            _wantedSlotIds[slot.Index] = slot.SelectedDevice.Id;
            QueueSave();
        }
        EvaluateWarnings();
        RefreshDiagnostics();
    }

    private string?[] GetWantedSlotIds()
    {
        var ids = new string?[MaxDevices];
        ids[0] = SelectedDeviceA?.Id ?? _wantedSlotIds[0];
        ids[1] = SelectedDeviceB?.Id ?? _wantedSlotIds[1];
        for (var i = 0; i < ExtraSlots.Count; i++)
            ids[i + 2] = ExtraSlots[i].SelectedDevice?.Id ?? _wantedSlotIds[i + 2];
        for (var i = ExtraSlots.Count + 2; i < MaxDevices; i++)
            ids[i] = _wantedSlotIds[i];
        return ids;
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
        OnPropertyChanged(nameof(HasOffset));
        OnPropertyChanged(nameof(HasAnyDelay));
        OnPropertyChanged(nameof(OffsetMagnitude));
        OnPropertyChanged(nameof(OffsetSummary));
        UpdateAddedLatency();
        QueueSave();
    }

    partial void OnVolumeAChanged(double value) { _engine.VolumeA = (float)(value / 100.0); QueueSave(); }
    partial void OnVolumeBChanged(double value) { _engine.VolumeB = (float)(value / 100.0); QueueSave(); }
    partial void OnMutedAChanged(bool value) => _engine.MutedA = value;
    partial void OnMutedBChanged(bool value) => _engine.MutedB = value;
    partial void OnBufferLatencyMsChanged(int value)
    {
        if (!IsRunning) UpdateAddedLatency();
        QueueSave();
    }
    partial void OnPlayOpeningAnimationChanged(bool value) => QueueSave();
    partial void OnBalanceAChanged(double value) => _engine.BalanceA = (float)(value / 100.0);
    partial void OnBalanceBChanged(double value) => _engine.BalanceB = (float)(value / 100.0);
    partial void OnSelectedDeviceAChanged(AudioDeviceInfo? value) => OnDeviceSelected(value, ref _wantedSlotIds[0]);
    partial void OnSelectedDeviceBChanged(AudioDeviceInfo? value) => OnDeviceSelected(value, ref _wantedSlotIds[1]);
    partial void OnSelectedCaptureDeviceChanged(AudioDeviceInfo? value) => OnDeviceSelected(value, ref _wantedCaptureId);
    partial void OnSelectedMicDeviceChanged(AudioDeviceInfo? value) => OnDeviceSelected(value, ref _wantedMicId);

    private void OnDeviceSelected(AudioDeviceInfo? device, ref string? wantedId)
    {
        if (_selectingAutomatically) return;
        if (device is not null)
        {
            wantedId = device.Id;
            QueueSave();
        }
        EvaluateWarnings();
        RefreshDiagnostics();
    }

    partial void OnIsRunningChanged(bool value) => OnPropertyChanged(nameof(ToggleButtonText));

    [RelayCommand]
    private Task RefreshDevicesAsync() => _refresh.RunAsync();

    private async Task LoadDevicesAsync()
    {
        try
        {
            var (renders, captures) = await Task.Run(() =>
                (_deviceService.GetRenderDevices(), _deviceService.GetCaptureDevices()));
            ShowDevices(renders, captures);
        }
        catch (Exception ex)
        {
            ShowWarning($"Could not read your audio devices: {ex.Message}");
        }
    }

    private void ShowDevices(IReadOnlyList<AudioDeviceInfo> renders, IReadOnlyList<AudioDeviceInfo> captures)
    {
        var captureId = IsRunning ? SelectedCaptureDevice?.Id : _wantedCaptureId;
        var wantedIds = new string?[MaxDevices];
        wantedIds[0] = IsRunning ? SelectedDeviceA?.Id : _wantedSlotIds[0];
        wantedIds[1] = IsRunning ? SelectedDeviceB?.Id : _wantedSlotIds[1];
        for (var i = 0; i < ExtraSlots.Count; i++)
            wantedIds[i + 2] = IsRunning ? ExtraSlots[i].SelectedDevice?.Id : _wantedSlotIds[i + 2];

        var micId = IsRunning ? SelectedMicDevice?.Id : _wantedMicId;

        _selectingAutomatically = true;
        try
        {
            ReplaceIfChanged(RenderDevices, renders);
            ReplaceIfChanged(CaptureDevices, captures);

            SelectedCaptureDevice = EarpiecePicker.PickSource(renders, captureId);

            var picked = EarpiecePicker.PickMany(renders, wantedIds, ActiveDeviceCount);
            SelectedDeviceA = picked[0];
            SelectedDeviceB = picked[1];
            for (var i = 0; i < ExtraSlots.Count; i++)
                ExtraSlots[i].SetDeviceSilently(picked[i + 2]);

            SelectedMicDevice = captures.FirstOrDefault(d => d.Id == micId)
                ?? captures.FirstOrDefault(d => !d.IsBluetooth && !d.IsLikelyHandsFree && !d.IsVirtualCable)
                ?? captures.FirstOrDefault();
        }
        finally
        {
            _selectingAutomatically = false;
        }

        EvaluateWarnings();
        RefreshDiagnostics();
    }

    private static void ReplaceIfChanged(ObservableCollection<AudioDeviceInfo> shown, IReadOnlyList<AudioDeviceInfo> found)
    {
        if (shown.SequenceEqual(found)) return;
        shown.Clear();
        foreach (var device in found) shown.Add(device);
    }

    [RelayCommand]
    private Task ToggleEngineAsync()
    {
        if (_engineSwitch.IsCompleted) _engineSwitch = IsRunning ? StopEngineAsync() : StartEngineAsync();
        return _engineSwitch;
    }

    private async Task StopEngineAsync()
    {
        ShowStopped("Stopping…");
        await Task.Run(_engine.Stop);
        StatusText = "Stopped";
        BufferHealthText = "Not running";
        UpdateAddedLatency();
        RefreshDiagnostics();
    }

    private async Task HandleDeviceLostAsync(string message)
    {
        ShowStopped(message);
        ShowWarning(message);
        try
        {
            await Task.Run(_engine.Stop);
        }
        catch (Exception ex)
        {
            message = $"{message} ({ex.Message})";
        }
        ShowStopped(message);
        ShowWarning(message);
    }

    private void ShowStopped(string status)
    {
        IsRunning = false;
        LevelA = 0;
        LevelB = 0;
        foreach (var s in ExtraSlots) s.Level = 0;
        StatusText = status;
    }

    private async Task StartEngineAsync()
    {
        if (SelectedCaptureDevice is not { } source)
        {
            ShowWarning("Choose an audio source first.");
            return;
        }

        var devices = GetActiveDevices();
        var ids = new List<string>(devices.Count);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < devices.Count; i++)
        {
            if (devices[i] is not { } d)
            {
                ShowWarning($"Choose a device for Earpiece {SlotLabels[i]} first (or reduce the device count).");
                return;
            }
            if (!seen.Add(d.Id))
            {
                ShowWarning($"Each earpiece slot must use a different device ({DeviceLabel.Title(d)} is selected twice).");
                return;
            }
            ids.Add(d.Id);
        }

        StatusText = $"Connecting to {ids.Count} earpieces…";
        IsStarting = true;
        try
        {
            ApplyControlsToEngine();
            var (useLoopback, bufferMs) = (UseLoopbackCapture, BufferLatencyMs);
            await Task.Run(() => _engine.Start(source.Id, ids,
                useLoopbackCapture: useLoopback, bufferLatencyMs: bufferMs));

            ApplyControlsToEngine();
            IsRunning = _engine.IsRunning;
            EvaluateWarnings();
            QueueSave();
        }
        catch (Exception ex)
        {
            IsRunning = false;
            StatusText = $"Failed to start: {ex.Message}";
            ShowWarning($"Could not start output: {ex.Message}");
        }
        finally
        {
            IsStarting = false;
        }
    }

    private void ApplyControlsToEngine()
    {
        if (IsDualMode)
        {
            _engine.SetDelay(0, OffsetMs > 0 ? OffsetMs : 0);
            _engine.SetDelay(1, OffsetMs < 0 ? -OffsetMs : 0);
        }
        else
        {
            _engine.SetDelay(0, _savedSlotConfigs[0].DelayMs);
            _engine.SetDelay(1, _savedSlotConfigs[1].DelayMs);
        }

        _engine.SetVolume(0, (float)(VolumeA / 100.0));
        _engine.SetVolume(1, (float)(VolumeB / 100.0));
        _engine.SetMuted(0, MutedA);
        _engine.SetMuted(1, MutedB);
        _engine.SetBalance(0, (float)(BalanceA / 100.0));
        _engine.SetBalance(1, (float)(BalanceB / 100.0));

        for (var i = 0; i < ExtraSlots.Count; i++)
        {
            var s = ExtraSlots[i];
            var idx = i + 2;
            _engine.SetDelay(idx, s.DelayMs);
            _engine.SetVolume(idx, (float)(s.Volume / 100.0));
            _engine.SetMuted(idx, s.IsMuted);
            _engine.SetBalance(idx, (float)(s.Balance / 100.0));
        }
    }

    [RelayCommand]
    private void NudgeDelay(string deltaText)
    {
        if (double.TryParse(deltaText, out var delta))
            OffsetMs = Math.Clamp(Math.Round(OffsetMs + delta, 1), -500, 500);
    }

    [RelayCommand]
    private void NudgeSlotA(string deltaText)
    {
        if (double.TryParse(deltaText, out var delta))
            DelayAMs = Math.Clamp(Math.Round(DelayAMs + delta, 1), 0, 500);
    }

    [RelayCommand]
    private void NudgeSlotB(string deltaText)
    {
        if (double.TryParse(deltaText, out var delta))
            DelayBMs = Math.Clamp(Math.Round(DelayBMs + delta, 1), 0, 500);
    }

    [RelayCommand]
    private void ResetDelay()
    {
        OffsetMs = 0;
        _savedSlotConfigs[0].DelayMs = 0;
        _savedSlotConfigs[1].DelayMs = 0;
        OnPropertyChanged(nameof(DelayAMs));
        OnPropertyChanged(nameof(DelayBMs));
        OnPropertyChanged(nameof(DelayAText));
        OnPropertyChanged(nameof(DelayBText));
        foreach (var s in ExtraSlots)
            s.DelayMs = 0;
        OnPropertyChanged(nameof(HasAnyDelay));
    }

    [RelayCommand]
    private void DismissWarning()
    {
        HasWarning = false;
        ClearWarningAction();
    }

    [RelayCommand]
    private void RunWarningAction()
    {
        var action = _warningAction;
        ClearWarningAction();
        action?.Invoke();
    }

    private void ClearWarningAction()
    {
        _warningAction = null;
        WarningActionText = string.Empty;
        HasWarningAction = false;
    }

    private void SetWarningAction(string label, Action action)
    {
        WarningActionText = label;
        _warningAction = action;
        HasWarningAction = true;
    }

    private async Task SwitchCaptureToAsync(AudioDeviceInfo target)
    {
        SelectedCaptureDevice = target;
        if (IsRunning)
        {
            await StopEngineAsync();
            await StartEngineAsync();
        }
    }

    [RelayCommand]
    private void SaveCurrentProfile()
    {
        var devices = GetActiveDevices();
        if (devices.Count < 2 || devices[0] is null || devices[1] is null)
        {
            ShowWarning("Select your earpieces before saving a group.");
            return;
        }

        var delays = GetActiveDelays();
        var defaultName = ActiveDeviceCount == 2
            ? $"{ShortName(devices[0]!.Name)} + {ShortName(devices[1]!.Name)}"
            : $"{ActiveDeviceCount} Earpieces ({ShortName(devices[0]!.Name)}…)";

        var name = string.IsNullOrWhiteSpace(NewProfileName) ? defaultName : NewProfileName.Trim();

        var slots = new List<OutputSlotConfig>(ActiveDeviceCount);
        for (var i = 0; i < ActiveDeviceCount; i++)
        {
            var vol = i == 0 ? VolumeA : i == 1 ? VolumeB : ExtraSlots[i - 2].Volume;
            var muted = i == 0 ? MutedA : i == 1 ? MutedB : ExtraSlots[i - 2].IsMuted;
            var bal = i == 0 ? BalanceA : i == 1 ? BalanceB : ExtraSlots[i - 2].Balance;
            slots.Add(new OutputSlotConfig
            {
                Label = SlotLabels[i],
                DeviceId = devices[i]?.Id ?? string.Empty,
                DeviceName = devices[i]?.Name ?? string.Empty,
                DelayMs = delays[i],
                Volume = (float)(vol / 100.0),
                Muted = muted,
                Balance = (float)(bal / 100.0)
            });
        }

        var profile = new PairProfile
        {
            Name = name,
            DeviceAId = devices[0]!.Id,
            DeviceAName = devices[0]!.Name,
            DeviceBId = devices[1]!.Id,
            DeviceBName = devices[1]!.Name,
            DelayAMs = delays[0],
            DelayBMs = delays[1],
            VolumeA = (float)(VolumeA / 100.0),
            VolumeB = (float)(VolumeB / 100.0),
            MutedA = MutedA,
            MutedB = MutedB,
            Slots = slots,
            LastSyncedUtc = DateTime.UtcNow
        };

        if (!TryChangeProfiles(() => _store.SaveProfile(profile))) return;
        NewProfileName = string.Empty;
        StatusText = $"Saved '{profile.Name}'";
    }

    [RelayCommand]
    private async Task LoadProfileAsync(PairProfile profile)
    {
        var effective = profile.GetEffectiveSlots();
        var targetCount = Math.Clamp(effective.Count, MinDevices, MaxDevices);

        await ChangeDeviceCountAsync(targetCount);

        var missing = new List<string>();
        _selectingAutomatically = true;
        try
        {
            for (var i = 0; i < effective.Count && i < targetCount; i++)
            {
                var cfg = effective[i];
                var dev = RenderDevices.FirstOrDefault(d => d.Id == cfg.DeviceId);
                if (dev is null && !string.IsNullOrWhiteSpace(cfg.DeviceName))
                    missing.Add(cfg.DeviceName);

                _savedSlotConfigs[i] = new OutputSlotConfig
                {
                    Label = SlotLabels[i],
                    DeviceId = cfg.DeviceId,
                    DeviceName = cfg.DeviceName,
                    DelayMs = cfg.DelayMs,
                    Volume = cfg.Volume,
                    Muted = cfg.Muted,
                    Balance = cfg.Balance
                };
                _wantedSlotIds[i] = cfg.DeviceId;

                if (i == 0)
                {
                    if (dev is not null) SelectedDeviceA = dev;
                    VolumeA = Math.Clamp(cfg.Volume * 100.0, 0, 150);
                    MutedA = cfg.Muted;
                    BalanceA = Math.Clamp(cfg.Balance * 100.0, -100, 100);
                }
                else if (i == 1)
                {
                    if (dev is not null) SelectedDeviceB = dev;
                    VolumeB = Math.Clamp(cfg.Volume * 100.0, 0, 150);
                    MutedB = cfg.Muted;
                    BalanceB = Math.Clamp(cfg.Balance * 100.0, -100, 100);
                }
                else
                {
                    var slot = ExtraSlots[i - 2];
                    if (dev is not null) slot.SetDeviceSilently(dev);
                    slot.ApplyConfig(cfg);
                }
            }

            if (IsDualMode)
                OffsetMs = Math.Clamp(effective[0].DelayMs - effective[1].DelayMs, -500, 500);
            else
            {
                OnPropertyChanged(nameof(DelayAMs));
                OnPropertyChanged(nameof(DelayBMs));
                OnPropertyChanged(nameof(DelayAText));
                OnPropertyChanged(nameof(DelayBText));
            }
        }
        finally
        {
            _selectingAutomatically = false;
        }

        ApplyControlsToEngine();
        EvaluateWarnings();
        UpdateAddedLatency();
        StatusText = $"Loaded '{profile.Name}'";
        if (missing.Count > 0)
            ShowWarning($"Not connected: {string.Join(", ", missing)}. Connect it, refresh, then load again.");
    }

    [RelayCommand]
    private void DeleteProfile(PairProfile profile)
    {
        if (TryChangeProfiles(() => _store.DeleteProfile(profile.Id)))
            StatusText = $"Deleted '{profile.Name}'";
    }

    private bool TryChangeProfiles(Action change)
    {
        try
        {
            change();
            ReloadProfiles();
            return true;
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            ShowWarning($"Couldn't update your saved pairs: {ex.Message}");
            return false;
        }
    }

    [RelayCommand]
    private async Task TestChimesAsync()
    {
        var devices = GetActiveDevices().Where(d => d is not null).Cast<AudioDeviceInfo>().ToList();
        if (devices.Count == 0)
        {
            ShowWarning("Select at least one earpiece to play a test chime.");
            return;
        }

        double[] notes = [440.0, 554.37, 659.25, 880.0];
        try
        {
            for (var i = 0; i < devices.Count; i++)
            {
                var label = SlotLabels[i];
                var freq = i < notes.Length ? notes[i] : 440.0;
                StatusText = $"Playing test chime on Earpiece {label} ({freq:F0} Hz)…";
                var devId = devices[i].Id;
                await Task.Run(() => CalibrationRunner.PlayTestToneAsync(devId, freq, 450));
                if (i < devices.Count - 1) await Task.Delay(120);
            }
            StatusText = $"Test chimes complete across {devices.Count} earpieces.";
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
        try
        {
            System.Windows.Clipboard.SetText(DiagnosticText);
            StatusText = "Diagnostic report copied to clipboard.";
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            ShowWarning("Another app is using the clipboard. Try copying again.");
        }
    }

    public void ApplyMultiSyncResult(MultiSyncResult result)
    {
        LastMultiSyncResult = result;
        if (!result.Success) return;

        for (var i = 0; i < result.Measurements.Count && i < ActiveDeviceCount; i++)
        {
            var delay = Math.Clamp(result.Measurements[i].DelayMs, 0, 500);
            _savedSlotConfigs[i].DelayMs = delay;
            if (i >= 2) ExtraSlots[i - 2].SetDelaySilently(delay);
        }

        if (IsDualMode && result.Measurements.Count >= 2)
        {
            var signedOffset = result.Measurements[0].DelayMs - result.Measurements[1].DelayMs;
            OffsetMs = Math.Clamp(signedOffset, -500, 500);
            var elapsed = (DateTime.UtcNow - _sessionStartUtc).TotalSeconds;
            _driftTracker.AddMeasurement(elapsed, signedOffset);
            OnPropertyChanged(nameof(DriftText));
        }
        else
        {
            OnPropertyChanged(nameof(DelayAMs));
            OnPropertyChanged(nameof(DelayBMs));
            OnPropertyChanged(nameof(DelayAText));
            OnPropertyChanged(nameof(DelayBText));
            OnPropertyChanged(nameof(HasAnyDelay));
        }

        ApplyControlsToEngine();
        UpdateAddedLatency();
        LastSyncSummary = $"Spread {result.MaxSpreadMs:F1} ms across {result.Measurements.Count} earpieces";
        StatusText = result.Message;
        RefreshDiagnostics();
        QueueSave();
    }

    private void OnTelemetryUpdated(object? sender, AudioTelemetry t)
    {
        _lastTelemetry = t;
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            if (!IsRunning) return;
            LevelA = Math.Clamp(t.PeakA * 100.0, 0, 100);
            LevelB = Math.Clamp(t.PeakB * 100.0, 0, 100);

            if (t.Slots is { Count: > 0 } slotStats)
            {
                for (var i = 0; i < ExtraSlots.Count && i + 2 < slotStats.Count; i++)
                    ExtraSlots[i].Level = Math.Clamp(slotStats[i + 2].Peak * 100.0, 0, 100);

                BufferHealthText = string.Join("\n", slotStats.Select((s, idx) =>
                    $"{SlotLabels[idx]}: {s.Backend}, {s.BufferFillPercent:F0}% full, {s.Dropouts} drops"));
            }
            else
            {
                BufferHealthText = $"A {t.BufferFillPercentA:F0}% full, {t.UnderrunsA} dropouts\nB {t.BufferFillPercentB:F0}% full, {t.UnderrunsB} dropouts";
            }

            AddedLatencyText = $"{t.TotalAddedLatencyMs:F0} ms";
        });
    }

    private void EvaluateWarnings()
    {
        var warnings = new List<string>();
        ClearWarningAction();

        var activeDevices = GetActiveDevices().Where(d => d is not null).Cast<AudioDeviceInfo>().ToList();
        var defaultRender = RenderDevices.FirstOrDefault(d => d.IsDefault);

        if (SelectedCaptureDevice is not null && defaultRender is not null &&
            SelectedCaptureDevice.Id != defaultRender.Id)
        {
            warnings.Add($"Windows is playing on {DeviceLabel.Title(defaultRender)}, not {DeviceLabel.Title(SelectedCaptureDevice)}. Switch to hear every earpiece.");
            SetWarningAction("Match Windows", () => _ = SwitchCaptureToAsync(defaultRender));
        }

        // HFP call-mode check with 1-click stereo twin fix
        var hfpIdx = -1;
        AudioDeviceInfo? hfpDev = null;
        var allSlots = GetActiveDevices();
        for (var i = 0; i < allSlots.Count; i++)
        {
            if (allSlots[i]?.IsLikelyHandsFree == true)
            {
                hfpIdx = i;
                hfpDev = allSlots[i];
                break;
            }
        }
        if (hfpDev is not null)
        {
            warnings.Add($"Earpiece {SlotLabels[hfpIdx]} is in call mode (low quality). Pick its stereo entry instead.");
            if (!HasWarningAction)
            {
                var stereo = EarpiecePicker.FindStereoMatch(RenderDevices, hfpDev);
                if (stereo is not null)
                {
                    var targetIdx = hfpIdx;
                    SetWarningAction("Use stereo", () =>
                    {
                        if (targetIdx == 0) SelectedDeviceA = stereo;
                        else if (targetIdx == 1) SelectedDeviceB = stereo;
                        else ExtraSlots[targetIdx - 2].SelectedDevice = stereo;
                    });
                }
            }
        }

        // Gentle Bluetooth chip hint for 3+ classic BT outputs
        var btCount = activeDevices.Count(d => d.IsBluetooth);
        if (btCount >= 3)
            warnings.Add($"{btCount} Bluetooth outputs selected. Most laptop Bluetooth adapters allow 1–2 at once — mix with wired or USB headsets if one fails to open.");

        var distinctRates = activeDevices.Where(d => d.SampleRate > 0).Select(d => d.SampleRate).Distinct().ToList();
        if (distinctRates.Count > 1)
            warnings.Add($"Sample rates differ ({string.Join(" / ", distinctRates)} Hz), so NirSync is resampling automatically.");

        if (SelectedMicDevice is not null && (SelectedMicDevice.IsBluetooth || SelectedMicDevice.IsLikelyHandsFree))
            warnings.Add("The Auto-Sync microphone looks like Bluetooth. Pick your laptop's built-in one so your earpieces stay in stereo.");

        if (SelectedCaptureDevice is not null && !SelectedCaptureDevice.IsVirtualCable &&
            activeDevices.Any(d => d.Id == SelectedCaptureDevice.Id))
        {
            warnings.Add("Mirror mode active! To adjust delay on every earpiece, set Windows output to Speakers or VB-Cable.");
            if (!HasWarningAction)
                SetWarningAction("Sound settings", OpenSoundSettings);
        }

        WarningBanner = string.Join("\n", warnings);
        HasWarning = warnings.Count > 0;

        if (!IsRunning && !IsStarting)
        {
            StatusText = RenderDevices.Count < 2
                ? "Connect a second earpiece or headset to begin"
                : $"Ready ({ActiveDeviceCount} devices) — press Start Sync and play any audio";
        }
    }

    public void ShowWarning(string message)
    {
        ClearWarningAction();
        WarningBanner = message;
        HasWarning = true;
    }

    private void UpdateAddedLatency()
    {
        var maxDelay = GetActiveDelays().DefaultIfEmpty(0).Max();
        AddedLatencyText = $"{BufferLatencyMs + maxDelay:F0} ms";
    }

    private void LoadSavedState()
    {
        var settings = _store.LoadSettings();
        ActiveDeviceCount = Math.Clamp(settings.ActiveDeviceCount, MinDevices, MaxDevices);
        BufferLatencyMs = Math.Clamp(settings.BufferLatencyMs, 20, 200);
        PlayOpeningAnimation = settings.PlayOpeningAnimation;
        _wantedCaptureId = settings.LastCaptureDeviceId;
        _wantedMicId = settings.LastMicDeviceId;

        if (settings.Slots.Count >= 2)
        {
            for (var i = 0; i < settings.Slots.Count && i < MaxDevices; i++)
            {
                _savedSlotConfigs[i] = settings.Slots[i];
                _wantedSlotIds[i] = settings.Slots[i].DeviceId;
            }
            VolumeA = Math.Clamp(_savedSlotConfigs[0].Volume * 100.0, 0, 150);
            VolumeB = Math.Clamp(_savedSlotConfigs[1].Volume * 100.0, 0, 150);
            OffsetMs = Math.Clamp(_savedSlotConfigs[0].DelayMs - _savedSlotConfigs[1].DelayMs, -500, 500);
        }
        else
        {
            _wantedSlotIds[0] = settings.LastDeviceAId;
            _wantedSlotIds[1] = settings.LastDeviceBId;
            OffsetMs = settings.LastDelayAMs - settings.LastDelayBMs;
            VolumeA = Math.Clamp(settings.LastVolumeA * 100.0, 0, 150);
            VolumeB = Math.Clamp(settings.LastVolumeB * 100.0, 0, 150);
            _savedSlotConfigs[0].DelayMs = settings.LastDelayAMs;
            _savedSlotConfigs[1].DelayMs = settings.LastDelayBMs;
            _savedSlotConfigs[0].Volume = settings.LastVolumeA;
            _savedSlotConfigs[1].Volume = settings.LastVolumeB;
        }

        ReloadProfiles();
    }

    private void ReloadProfiles()
    {
        Profiles.Clear();
        foreach (var p in _store.LoadProfiles())
            Profiles.Add(p);
        OnPropertyChanged(nameof(HasNoProfiles));
    }

    private void QueueSave()
    {
        if (_selectingAutomatically) return;
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private void SaveNow()
    {
        _saveTimer.Stop();
        var delays = GetActiveDelays();
        for (var i = 0; i < ExtraSlots.Count; i++)
            _savedSlotConfigs[i + 2] = ExtraSlots[i].ToConfig();
        _savedSlotConfigs[0].DeviceId = _wantedSlotIds[0] ?? string.Empty;
        _savedSlotConfigs[0].DelayMs = delays[0];
        _savedSlotConfigs[0].Volume = (float)(VolumeA / 100.0);
        _savedSlotConfigs[1].DeviceId = _wantedSlotIds[1] ?? string.Empty;
        _savedSlotConfigs[1].DelayMs = delays[1];
        _savedSlotConfigs[1].Volume = (float)(VolumeB / 100.0);

        try
        {
            _store.SaveSettings(new AppSettings
            {
                LastCaptureDeviceId = _wantedCaptureId,
                LastDeviceAId = _wantedSlotIds[0],
                LastDeviceBId = _wantedSlotIds[1],
                LastMicDeviceId = _wantedMicId,
                LastDelayAMs = delays[0],
                LastDelayBMs = delays[1],
                LastVolumeA = (float)(VolumeA / 100.0),
                LastVolumeB = (float)(VolumeB / 100.0),
                BufferLatencyMs = BufferLatencyMs,
                PlayOpeningAnimation = PlayOpeningAnimation,
                ActiveDeviceCount = ActiveDeviceCount,
                Slots = _savedSlotConfigs.Take(ActiveDeviceCount).ToList()
            });
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            StatusText = $"Couldn't save your settings: {ex.Message}";
        }
    }

    private void RefreshDiagnostics()
    {
        var devices = GetActiveDevices();
        var delays = GetActiveDelays();
        var list = devices
            .Select((d, i) => (SlotLabels[i], d, i < delays.Count ? delays[i] : 0))
            .ToList();

        DiagnosticText = DiagnosticReportBuilder.BuildMulti(
            SelectedCaptureDevice,
            list,
            SelectedMicDevice,
            LastMultiSyncResult,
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
        if (_saveTimer.IsEnabled) SaveNow();
        Task.Run(_engine.Dispose).Wait(EngineCloseTimeout);
        _deviceService.Dispose();
    }
}
