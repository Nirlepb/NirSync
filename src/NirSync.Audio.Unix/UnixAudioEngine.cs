using NirSync.Core.Interfaces;
using NirSync.Core.Models;

namespace NirSync.Audio.Unix;

/// <summary>
/// Cross-platform device service for Linux (PipeWire/PulseAudio via pactl) and macOS (CoreAudio via system_profiler).
/// </summary>
public sealed class UnixDeviceService : IDeviceService
{
    private readonly IProcessRunner _runner;
    private readonly Timer? _pollTimer;
    private string _lastSignature = string.Empty;

    public event EventHandler? DevicesChanged;

    public UnixDeviceService(IProcessRunner? runner = null)
    {
        _runner = runner ?? new SystemProcessRunner();
        // Lightweight periodic check for newly plugged/paired headphones on Unix
        _pollTimer = new Timer(_ => CheckForChanges(), null, TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(4));
    }

    public IReadOnlyList<AudioDeviceInfo> GetRenderDevices()
        => OperatingSystem.IsMacOS()
            ? GetMacDevices(AudioDeviceFlow.Render)
            : GetLinuxDevices(AudioDeviceFlow.Render);

    public IReadOnlyList<AudioDeviceInfo> GetCaptureDevices()
        => OperatingSystem.IsMacOS()
            ? GetMacDevices(AudioDeviceFlow.Capture)
            : GetLinuxDevices(AudioDeviceFlow.Capture);

    public AudioDeviceInfo? GetDefaultRenderDevice() => GetRenderDevices().FirstOrDefault(d => d.IsDefault);
    public AudioDeviceInfo? GetDefaultCaptureDevice() => GetCaptureDevices().FirstOrDefault(d => d.IsDefault);

    private IReadOnlyList<AudioDeviceInfo> GetLinuxDevices(AudioDeviceFlow flow)
    {
        var kind = flow == AudioDeviceFlow.Render ? "sinks" : "sources";
        var defaultKind = flow == AudioDeviceFlow.Render ? "get-default-sink" : "get-default-source";
        var defaultName = _runner.Run("pactl", defaultKind).StdOut.Trim();

        var jsonResult = _runner.Run("pactl", $"-f json list {kind}");
        if (jsonResult.Success)
        {
            var parsed = LinuxPactlParser.ParseJson(jsonResult.StdOut, flow, defaultName);
            if (parsed.Count > 0) return parsed;
        }

        var shortResult = _runner.Run("pactl", $"list short {kind}");
        return shortResult.Success
            ? LinuxPactlParser.ParseShortList(shortResult.StdOut, flow, defaultName)
            : [];
    }

    private IReadOnlyList<AudioDeviceInfo> GetMacDevices(AudioDeviceFlow flow)
    {
        var result = _runner.Run("system_profiler", "SPAudioDataType -json", timeoutMs: 8000);
        return result.Success
            ? MacAudioParser.ParseSystemProfilerJson(result.StdOut, flow)
            : [];
    }

    private void CheckForChanges()
    {
        try
        {
            var sig = string.Join("|", GetRenderDevices().Select(d => d.Id));
            if (_lastSignature.Length > 0 && sig != _lastSignature)
                DevicesChanged?.Invoke(this, EventArgs.Empty);
            _lastSignature = sig;
        }
        catch { }
    }

    public void Dispose() => _pollTimer?.Dispose();
}

/// <summary>
/// Cross-platform audio engine:
/// - Linux (PipeWire / PulseAudio): creates a real `module-combine-sink` for 2–4 outputs with
///   per-sink latency offsets (ms), independent volume (0–150%), and mute.
/// - macOS (CoreAudio): manages volume/mute and guides native Multi-Output Device creation
///   via Audio MIDI Setup (with SwitchAudioSource integration when installed).
/// </summary>
public sealed class UnixAudioEngine : IAudioEngine
{
    private const string CombineSinkName = "NirSync_Combined";
    private const int MaxOutputs = 4;

    private readonly IProcessRunner _runner;
    private readonly List<string> _activeIds = [];
    private readonly double[] _delays = new double[MaxOutputs];
    private readonly float[] _volumes = [1f, 1f, 1f, 1f];
    private readonly bool[] _muted = new bool[MaxOutputs];
    private readonly float[] _balances = new float[MaxOutputs];
    private string? _moduleId;
    private string? _previousDefaultSink;

    public bool IsRunning { get; private set; }
    public int OutputCount => _activeIds.Count;

    public double DelayAMs { get => _delays[0]; set => SetDelay(0, value); }
    public double DelayBMs { get => _delays[1]; set => SetDelay(1, value); }
    public float VolumeA { get => _volumes[0]; set => SetVolume(0, value); }
    public float VolumeB { get => _volumes[1]; set => SetVolume(1, value); }
    public bool MutedA { get => _muted[0]; set => SetMuted(0, value); }
    public bool MutedB { get => _muted[1]; set => SetMuted(1, value); }
    public float BalanceA { get => _balances[0]; set => SetBalance(0, value); }
    public float BalanceB { get => _balances[1]; set => SetBalance(1, value); }

    public event EventHandler<AudioTelemetry>? TelemetryUpdated;
    public event EventHandler<string>? StatusChanged;
    public event EventHandler<string>? DeviceLost;

    public UnixAudioEngine(IProcessRunner? runner = null)
    {
        _runner = runner ?? new SystemProcessRunner();
    }

    public void Start(string captureDeviceId, string deviceAId, string deviceBId, bool useLoopbackCapture = true, int bufferLatencyMs = 60)
        => Start(captureDeviceId, [deviceAId, deviceBId], useLoopbackCapture, bufferLatencyMs);

    public void Start(string captureDeviceId, IReadOnlyList<string> outputDeviceIds, bool useLoopbackCapture = true, int bufferLatencyMs = 60)
    {
        Stop();
        if (outputDeviceIds.Count < 2)
            throw new InvalidOperationException("Select at least 2 output devices.");

        _activeIds.Clear();
        _activeIds.AddRange(outputDeviceIds.Take(MaxOutputs));

        if (OperatingSystem.IsLinux())
        {
            StartLinuxCombineSink();
        }
        else if (OperatingSystem.IsMacOS())
        {
            StartMacMultiOutputGuidance();
        }
        else
        {
            throw new PlatformNotSupportedException("UnixAudioEngine only runs on Linux or macOS.");
        }

        IsRunning = true;
        TelemetryUpdated?.Invoke(this, new AudioTelemetry(0, 0, 0, 0, _delays.Max() + bufferLatencyMs, 100, 100, 0, 0));
    }

    public void Stop()
    {
        if (OperatingSystem.IsLinux())
        {
            if (!string.IsNullOrEmpty(_previousDefaultSink))
            {
                _runner.Run("pactl", $"set-default-sink \"{_previousDefaultSink}\"");
                _previousDefaultSink = null;
            }
            if (!string.IsNullOrEmpty(_moduleId))
            {
                _runner.Run("pactl", $"unload-module {_moduleId}");
                _moduleId = null;
            }
        }

        _activeIds.Clear();
        if (IsRunning)
        {
            IsRunning = false;
            StatusChanged?.Invoke(this, "Stopped.");
        }
    }

    public void SetDelay(int index, double delayMs)
    {
        if ((uint)index >= MaxOutputs) return;
        _delays[index] = Math.Clamp(delayMs, 0, 1500);
        if (!IsRunning || index >= _activeIds.Count || !OperatingSystem.IsLinux()) return;

        // PipeWire/PulseAudio port latency offset is expressed in microseconds (negative/positive)
        var usec = (int)Math.Round(_delays[index] * 1000.0);
        var sinkId = _activeIds[index];
        var port = FindActivePort(sinkId);
        if (!string.IsNullOrEmpty(port))
            _runner.Run("pactl", $"set-port-latency-offset \"{sinkId}\" \"{port}\" {usec}");
    }

    public void SetVolume(int index, float volume)
    {
        if ((uint)index >= MaxOutputs) return;
        _volumes[index] = Math.Clamp(volume, 0f, 1.5f);
        if (!IsRunning || index >= _activeIds.Count) return;

        var pct = (int)Math.Round(_volumes[index] * 100.0);
        if (OperatingSystem.IsLinux())
        {
            var r = _runner.Run("pactl", $"set-sink-volume \"{_activeIds[index]}\" {pct}%");
            if (!r.Success && r.StdErr.Contains("No such entity", StringComparison.OrdinalIgnoreCase))
                DeviceLost?.Invoke(this, $"Earpiece {index + 1} disconnected.");
        }
        else if (OperatingSystem.IsMacOS())
        {
            _runner.Run("osascript", $"-e \"set volume output volume {Math.Clamp(pct, 0, 100)}\"");
        }
    }

    public void SetMuted(int index, bool muted)
    {
        if ((uint)index >= MaxOutputs) return;
        _muted[index] = muted;
        if (!IsRunning || index >= _activeIds.Count) return;

        if (OperatingSystem.IsLinux())
        {
            var r = _runner.Run("pactl", $"set-sink-mute \"{_activeIds[index]}\" {(muted ? 1 : 0)}");
            if (!r.Success && r.StdErr.Contains("No such entity", StringComparison.OrdinalIgnoreCase))
                DeviceLost?.Invoke(this, $"Earpiece {index + 1} disconnected.");
        }
        else if (OperatingSystem.IsMacOS())
        {
            _runner.Run("osascript", $"-e \"set volume output muted {(muted ? "true" : "false")}\"");
        }
    }

    public void SetBalance(int index, float balance)
    {
        if ((uint)index >= MaxOutputs) return;
        _balances[index] = Math.Clamp(balance, -1f, 1f);
    }

    public void AddOutput(string deviceId, double delayMs = 0, float volume = 1.0f, bool muted = false, float balance = 0f)
    {
        if (_activeIds.Count >= MaxOutputs) return;
        _activeIds.Add(deviceId);
        var idx = _activeIds.Count - 1;
        _delays[idx] = delayMs;
        _volumes[idx] = volume;
        _muted[idx] = muted;
        _balances[idx] = balance;
        if (IsRunning && OperatingSystem.IsLinux())
            StartLinuxCombineSink();
    }

    public void RemoveOutput(int index)
    {
        if ((uint)index >= (uint)_activeIds.Count || _activeIds.Count <= 2) return;
        _activeIds.RemoveAt(index);
        if (IsRunning && OperatingSystem.IsLinux())
            StartLinuxCombineSink();
    }

    private void StartLinuxCombineSink()
    {
        if (!_runner.CommandExists("pactl"))
            throw new InvalidOperationException("`pactl` was not found. Install pipewire-pulse or pulseaudio-utils and retry.");

        // Unload any previous combine sink first
        if (!string.IsNullOrEmpty(_moduleId))
        {
            _runner.Run("pactl", $"unload-module {_moduleId}");
            _moduleId = null;
        }

        _previousDefaultSink ??= _runner.Run("pactl", "get-default-sink").StdOut.Trim();
        var slaves = string.Join(",", _activeIds);
        var load = _runner.Run(
            "pactl",
            $"load-module module-combine-sink sink_name={CombineSinkName} sink_properties=device.description=NirSync_Combined slaves=\"{slaves}\"");

        if (!load.Success)
            throw new InvalidOperationException($"Could not create combined audio sink: {load.StdErr.Trim()}");

        _moduleId = load.StdOut.Trim();
        _runner.Run("pactl", $"set-default-sink {CombineSinkName}");

        for (var i = 0; i < _activeIds.Count; i++)
        {
            SetVolume(i, _volumes[i]);
            SetMuted(i, _muted[i]);
            SetDelay(i, _delays[i]);
        }

        StatusChanged?.Invoke(this, $"PipeWire/PulseAudio active — streaming to {_activeIds.Count} devices via NirSync_Combined");
    }

    private void StartMacMultiOutputGuidance()
    {
        // Select an existing Multi-Output Device if the user created one
        if (_runner.CommandExists("SwitchAudioSource"))
        {
            var list = _runner.Run("SwitchAudioSource", "-a -t output").StdOut;
            var multi = list.Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .FirstOrDefault(l => l.Contains("Multi-Output", StringComparison.OrdinalIgnoreCase) ||
                                     l.Contains("NirSync", StringComparison.OrdinalIgnoreCase));
            if (multi is not null)
            {
                _runner.Run("SwitchAudioSource", $"-s \"{multi.Trim()}\"");
                StatusChanged?.Invoke(this, $"macOS active — routing through '{multi.Trim()}'");
                return;
            }
        }

        StatusChanged?.Invoke(this, "macOS ready — open Audio MIDI Setup → '+' → Multi-Output Device and check your earpieces!");
    }

    private string? FindActivePort(string sinkId)
    {
        var result = _runner.Run("pactl", "list sinks");
        if (!result.Success) return null;

        var inTarget = false;
        foreach (var raw in result.StdOut.Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith("Name:", StringComparison.Ordinal))
            {
                inTarget = line["Name:".Length..].Trim().Equals(sinkId, StringComparison.OrdinalIgnoreCase);
            }
            else if (inTarget && line.StartsWith("Active Port:", StringComparison.Ordinal))
            {
                return line["Active Port:".Length..].Trim();
            }
        }
        return null;
    }

    public void Dispose() => Stop();
}
