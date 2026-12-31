using System.Collections.ObjectModel;
using System.Diagnostics;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NirSync.Audio.Unix;
using NirSync.Core.Interfaces;
using NirSync.Core.Models;
using NirSync.Core.Services;

namespace NirSync.CrossPlatform;

public sealed partial class SlotItemViewModel : ObservableObject
{
    private readonly Action<SlotItemViewModel> _onChanged;
    private readonly Action<SlotItemViewModel> _onRemove;

    public int Index { get; }
    public string Label { get; }
    public string Title => $"Earpiece {Label}";
    public IBrush AccentBrush { get; }
    public bool CanRemove { get; }

    [ObservableProperty] private AudioDeviceInfo? _selectedDevice;
    [ObservableProperty] private double _volume = 100;
    [ObservableProperty] private bool _isMuted;
    [ObservableProperty] private double _delayMs;

    public string DelayText => DelayMs < 0.05 ? "0.0 ms" : $"+{DelayMs:F1} ms";

    public SlotItemViewModel(
        int index,
        string label,
        string accentHex,
        bool canRemove,
        Action<SlotItemViewModel> onChanged,
        Action<SlotItemViewModel> onRemove)
    {
        Index = index;
        Label = label;
        AccentBrush = new SolidColorBrush(Color.Parse(accentHex));
        CanRemove = canRemove;
        _onChanged = onChanged;
        _onRemove = onRemove;
    }

    partial void OnVolumeChanged(double value) => _onChanged(this);
    partial void OnIsMutedChanged(bool value) => _onChanged(this);
    partial void OnDelayMsChanged(double value)
    {
        OnPropertyChanged(nameof(DelayText));
        _onChanged(this);
    }

    [RelayCommand]
    private void Nudge(string deltaText)
    {
        if (double.TryParse(deltaText, out var delta))
            DelayMs = Math.Clamp(Math.Round(DelayMs + delta, 1), 0, 500);
    }

    [RelayCommand]
    private void Remove() => _onRemove(this);
}

public sealed partial class CrossPlatformMainViewModel : ObservableObject, IDisposable
{
    private static readonly string[] Labels = ["A", "B", "C", "D"];
    private static readonly string[] AccentHex = ["#6CB6FF", "#FFB340", "#5FE07F", "#C09EFF"];

    private readonly IDeviceService _deviceService;
    private readonly IAudioEngine _engine;
    private readonly IProfileStore _store;

    public ObservableCollection<AudioDeviceInfo> RenderDevices { get; } = [];
    public ObservableCollection<SlotItemViewModel> Slots { get; } = [];
    public ObservableCollection<PairProfile> Profiles { get; } = [];

    [ObservableProperty] private int _deviceCount = 2;
    [ObservableProperty] private bool _isRunning;
    [ObservableProperty] private string _statusText = "Ready";
    [ObservableProperty] private string _platformHint = string.Empty;
    [ObservableProperty] private string _newProfileName = string.Empty;

    public string ToggleButtonText => IsRunning ? "Stop Sync" : "Start Sync";
    public string PlatformName => OperatingSystem.IsMacOS()
        ? "macOS (CoreAudio)"
        : OperatingSystem.IsLinux()
            ? "Linux (PipeWire / PulseAudio)"
            : "Cross-Platform Preview";

    public string PlatformActionLabel => OperatingSystem.IsMacOS()
        ? "Open Audio MIDI Setup"
        : "Open Sound Settings";

    public CrossPlatformMainViewModel()
    {
        _deviceService = new UnixDeviceService();
        _engine = new UnixAudioEngine();
        _store = new JsonProfileStore();

        _engine.StatusChanged += (_, msg) => StatusText = msg;
        PlatformHint = OperatingSystem.IsMacOS()
            ? "On macOS, create a Multi-Output Device in Audio MIDI Setup for dual Bluetooth/USB playback."
            : OperatingSystem.IsLinux()
                ? "On Linux, NirSync creates a virtual PipeWire/PulseAudio combine sink automatically."
                : "Running in preview mode — audio routing activates automatically on Linux & macOS.";

        LoadProfiles();
        RebuildSlots(2);
        RefreshDevices();
    }

    partial void OnIsRunningChanged(bool value) => OnPropertyChanged(nameof(ToggleButtonText));

    [RelayCommand]
    public void RefreshDevices()
    {
        try
        {
            var found = _deviceService.GetRenderDevices();
            RenderDevices.Clear();
            foreach (var d in found) RenderDevices.Add(d);

            var wanted = Slots.Select(s => s.SelectedDevice?.Id).ToList();
            var picked = EarpiecePicker.PickMany(found, wanted, DeviceCount);
            for (var i = 0; i < Slots.Count && i < picked.Count; i++)
                Slots[i].SelectedDevice = picked[i];

            StatusText = found.Count < 2
                ? "Connect at least 2 audio devices (Bluetooth, USB, or wired) and click Refresh."
                : $"Found {found.Count} devices — ready for {DeviceCount}-device sync.";
        }
        catch (Exception ex)
        {
            StatusText = $"Could not list devices: {ex.Message}";
        }
    }

    [RelayCommand]
    private void SetDeviceCount(string countText)
    {
        if (!int.TryParse(countText, out var count)) return;
        count = Math.Clamp(count, 2, 4);
        if (count == DeviceCount) return;

        DeviceCount = count;
        RebuildSlots(count);
        RefreshDevices();
    }

    [RelayCommand]
    private void ToggleEngine()
    {
        if (IsRunning)
        {
            _engine.Stop();
            IsRunning = false;
            return;
        }

        var ids = Slots.Where(s => s.SelectedDevice is not null).Select(s => s.SelectedDevice!.Id).ToList();
        if (ids.Count < 2)
        {
            StatusText = "Select a device for every active earpiece slot first.";
            return;
        }

        try
        {
            _engine.Start(ids[0], ids, useLoopbackCapture: true, bufferLatencyMs: 60);
            IsRunning = _engine.IsRunning;
        }
        catch (Exception ex)
        {
            IsRunning = false;
            StatusText = ex.Message;
        }
    }

    [RelayCommand]
    private void OpenPlatformAudioTool()
    {
        try
        {
            if (OperatingSystem.IsMacOS())
                Process.Start(new ProcessStartInfo("open", "-a \"Audio MIDI Setup\"") { UseShellExecute = false });
            else if (OperatingSystem.IsLinux())
                Process.Start(new ProcessStartInfo("pavucontrol") { UseShellExecute = false });
        }
        catch (Exception ex)
        {
            StatusText = $"Could not open audio utility: {ex.Message}";
        }
    }

    [RelayCommand]
    private void SaveProfile()
    {
        var configs = Slots.Select(s => new OutputSlotConfig
        {
            Label = s.Label,
            DeviceId = s.SelectedDevice?.Id ?? string.Empty,
            DeviceName = s.SelectedDevice?.Name ?? string.Empty,
            DelayMs = s.DelayMs,
            Volume = (float)(s.Volume / 100.0),
            Muted = s.IsMuted
        }).ToList();

        var name = string.IsNullOrWhiteSpace(NewProfileName)
            ? $"{DeviceCount} Earpieces"
            : NewProfileName.Trim();

        _store.SaveProfile(new PairProfile
        {
            Name = name,
            DeviceAId = configs[0].DeviceId,
            DeviceAName = configs[0].DeviceName,
            DeviceBId = configs.Count > 1 ? configs[1].DeviceId : string.Empty,
            DeviceBName = configs.Count > 1 ? configs[1].DeviceName : string.Empty,
            DelayAMs = configs[0].DelayMs,
            DelayBMs = configs.Count > 1 ? configs[1].DelayMs : 0,
            Slots = configs,
            LastSyncedUtc = DateTime.UtcNow
        });

        NewProfileName = string.Empty;
        LoadProfiles();
        StatusText = $"Saved '{name}'.";
    }

    [RelayCommand]
    private void ResetDelays()
    {
        foreach (var s in Slots) s.DelayMs = 0;
    }

    private void RebuildSlots(int count)
    {
        var previous = Slots.Select(s => s.SelectedDevice).ToList();
        Slots.Clear();
        for (var i = 0; i < count; i++)
        {
            var vm = new SlotItemViewModel(
                index: i,
                label: Labels[i],
                accentHex: AccentHex[i],
                canRemove: i >= 2,
                onChanged: s =>
                {
                    _engine.SetDelay(s.Index, s.DelayMs);
                    _engine.SetVolume(s.Index, (float)(s.Volume / 100.0));
                    _engine.SetMuted(s.Index, s.IsMuted);
                },
                onRemove: s => SetDeviceCount(Math.Max(2, s.Index).ToString()));
            if (i < previous.Count) vm.SelectedDevice = previous[i];
            Slots.Add(vm);
        }
    }

    private void LoadProfiles()
    {
        Profiles.Clear();
        foreach (var p in _store.LoadProfiles())
            Profiles.Add(p);
    }

    public void Dispose()
    {
        _engine.Dispose();
        _deviceService.Dispose();
    }
}
