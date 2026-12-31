using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NirSync.Core.Models;

namespace NirSync.App.ViewModels;

/// <summary>
/// Observable state for one earpiece slot (A, B, C, or D) in multi-device mode.
/// </summary>
public sealed partial class EarpieceSlotViewModel : ObservableObject
{
    private readonly Action<EarpieceSlotViewModel> _onChanged;
    private readonly Action<EarpieceSlotViewModel>? _onDeviceSelected;
    private readonly Action<EarpieceSlotViewModel>? _onRemove;
    private bool _suppressCallbacks;

    public int Index { get; set; }
    public string Label { get; }
    public string Title => $"Earpiece {Label}";
    public string AccentKey { get; }
    public string VolumeFillKey { get; }
    public bool CanRemove { get; }

    [ObservableProperty] private AudioDeviceInfo? _selectedDevice;
    [ObservableProperty] private double _level;
    [ObservableProperty] private double _volume = 100;
    [ObservableProperty] private bool _isMuted;
    [ObservableProperty] private double _balance;
    [ObservableProperty] private double _delayMs;

    public string DelayText => DelayMs < 0.05 ? "0.0 ms" : $"+{DelayMs:F1} ms";

    public EarpieceSlotViewModel(
        int index,
        string label,
        string accentKey,
        string volumeFillKey,
        bool canRemove,
        Action<EarpieceSlotViewModel> onChanged,
        Action<EarpieceSlotViewModel>? onDeviceSelected = null,
        Action<EarpieceSlotViewModel>? onRemove = null)
    {
        Index = index;
        Label = label;
        AccentKey = accentKey;
        VolumeFillKey = volumeFillKey;
        CanRemove = canRemove;
        _onChanged = onChanged;
        _onDeviceSelected = onDeviceSelected;
        _onRemove = onRemove;
    }

    public void SetDeviceSilently(AudioDeviceInfo? device)
    {
        _suppressCallbacks = true;
        SelectedDevice = device;
        _suppressCallbacks = false;
    }

    public void SetDelaySilently(double delayMs)
    {
        _suppressCallbacks = true;
        DelayMs = Math.Clamp(delayMs, 0, 500);
        OnPropertyChanged(nameof(DelayText));
        _suppressCallbacks = false;
    }

    public void ApplyConfig(OutputSlotConfig cfg)
    {
        _suppressCallbacks = true;
        DelayMs = Math.Clamp(cfg.DelayMs, 0, 500);
        Volume = Math.Clamp(cfg.Volume * 100.0, 0, 150);
        IsMuted = cfg.Muted;
        Balance = Math.Clamp(cfg.Balance * 100.0, -100, 100);
        OnPropertyChanged(nameof(DelayText));
        _suppressCallbacks = false;
    }

    public OutputSlotConfig ToConfig() => new()
    {
        Label = Label,
        DeviceId = SelectedDevice?.Id ?? string.Empty,
        DeviceName = SelectedDevice?.Name ?? string.Empty,
        DelayMs = DelayMs,
        Volume = (float)(Volume / 100.0),
        Muted = IsMuted,
        Balance = (float)(Balance / 100.0)
    };

    partial void OnSelectedDeviceChanged(AudioDeviceInfo? value)
    {
        if (!_suppressCallbacks) _onDeviceSelected?.Invoke(this);
    }

    partial void OnVolumeChanged(double value)
    {
        if (!_suppressCallbacks) _onChanged(this);
    }

    partial void OnIsMutedChanged(bool value)
    {
        if (!_suppressCallbacks) _onChanged(this);
    }

    partial void OnBalanceChanged(double value)
    {
        if (!_suppressCallbacks) _onChanged(this);
    }

    partial void OnDelayMsChanged(double value)
    {
        var clamped = Math.Clamp(value, 0, 500);
        if (Math.Abs(clamped - value) > 0.001)
        {
            DelayMs = clamped;
            return;
        }
        OnPropertyChanged(nameof(DelayText));
        if (!_suppressCallbacks) _onChanged(this);
    }

    [RelayCommand]
    private void NudgeDelay(string deltaText)
    {
        if (double.TryParse(deltaText, out var delta))
            DelayMs = Math.Clamp(Math.Round(DelayMs + delta, 1), 0, 500);
    }

    [RelayCommand]
    private void Remove() => _onRemove?.Invoke(this);
}
