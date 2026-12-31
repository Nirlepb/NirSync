using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NirSync.Core.Interfaces;
using NirSync.Core.Models;

namespace NirSync.Audio;

/// <summary>
/// Captures one Windows audio source (loopback or virtual cable capture) and streams
/// synchronized copies to 2–4 output devices with live hot-add/remove, independent delay,
/// volume, mute, balance, soft limiting, resampling, 4-tier fallback, and live telemetry.
/// </summary>
public sealed class DualAudioEngine : IAudioEngine
{
    private const int MaxOutputs = 4;
    private static readonly string[] SlotLabels = ["A", "B", "C", "D"];

    private readonly object _lifecycleLock = new();
    private SourceCapture? _capture;
    private SlotEntry[] _slots = [];
    private string _captureDeviceId = string.Empty;
    private bool _useLoopbackCapture = true;
    private Timer? _telemetryTimer;
    private MMDeviceEnumerator? _enumerator;
    private int _captureSampleRate = 48000;
    private int _bufferLatencyMs = 60;
    private float[] _captureScratch = [];
    private float[] _stereoScratch = [];
    private float _capturePeak;
    private float _captureRms;
    private bool _disposed;

    // Desired parameters preserved across Stop/Start for up to 4 slots
    private readonly double[] _desiredDelayMs = new double[MaxOutputs];
    private readonly float[] _desiredVolume = [1f, 1f, 1f, 1f];
    private readonly bool[] _desiredMuted = new bool[MaxOutputs];
    private readonly float[] _desiredBalance = new float[MaxOutputs];

    public bool IsRunning { get; private set; }
    public int OutputCount => Volatile.Read(ref _slots).Length;

    public double DelayAMs { get => _desiredDelayMs[0]; set => SetDelay(0, value); }
    public double DelayBMs { get => _desiredDelayMs[1]; set => SetDelay(1, value); }
    public float VolumeA { get => _desiredVolume[0]; set => SetVolume(0, value); }
    public float VolumeB { get => _desiredVolume[1]; set => SetVolume(1, value); }
    public bool MutedA { get => _desiredMuted[0]; set => SetMuted(0, value); }
    public bool MutedB { get => _desiredMuted[1]; set => SetMuted(1, value); }
    public float BalanceA { get => _desiredBalance[0]; set => SetBalance(0, value); }
    public float BalanceB { get => _desiredBalance[1]; set => SetBalance(1, value); }

    public event EventHandler<AudioTelemetry>? TelemetryUpdated;
    public event EventHandler<string>? StatusChanged;
    public event EventHandler<string>? DeviceLost;

    public void SetDelay(int index, double delayMs)
    {
        if ((uint)index >= MaxOutputs) return;
        var clamped = Math.Clamp(delayMs, 0, 1500);
        _desiredDelayMs[index] = clamped;
        var slots = Volatile.Read(ref _slots);
        if (index < slots.Length && slots[index].Branch is { } branch)
            branch.DelayLine.DelayMs = clamped;
    }

    public void SetVolume(int index, float volume)
    {
        if ((uint)index >= MaxOutputs) return;
        var clamped = Math.Clamp(volume, 0f, 1.5f);
        _desiredVolume[index] = clamped;
        var slots = Volatile.Read(ref _slots);
        if (index < slots.Length && slots[index].Branch is { } branch)
            branch.Volume = clamped;
    }

    public void SetMuted(int index, bool muted)
    {
        if ((uint)index >= MaxOutputs) return;
        _desiredMuted[index] = muted;
        var slots = Volatile.Read(ref _slots);
        if (index < slots.Length && slots[index].Branch is { } branch)
            branch.Muted = muted;
    }

    public void SetBalance(int index, float balance)
    {
        if ((uint)index >= MaxOutputs) return;
        var clamped = Math.Clamp(balance, -1f, 1f);
        _desiredBalance[index] = clamped;
        var slots = Volatile.Read(ref _slots);
        if (index < slots.Length && slots[index].Branch is { } branch)
            branch.Balance = clamped;
    }

    public void Start(string captureDeviceId, string deviceAId, string deviceBId, bool useLoopbackCapture = true, int bufferLatencyMs = 60)
        => Start(captureDeviceId, [deviceAId, deviceBId], useLoopbackCapture, bufferLatencyMs);

    public void Start(string captureDeviceId, IReadOnlyList<string> outputDeviceIds, bool useLoopbackCapture = true, int bufferLatencyMs = 60)
    {
        lock (_lifecycleLock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            StopInternal();

            if (outputDeviceIds.Count < 2)
                throw new InvalidOperationException("Select at least 2 output devices.");
            if (outputDeviceIds.Count > MaxOutputs)
                throw new InvalidOperationException($"At most {MaxOutputs} simultaneous output devices are supported.");

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var id in outputDeviceIds)
            {
                if (!seen.Add(id))
                    throw new InvalidOperationException("Each earpiece slot must use a different output device.");
            }

            _captureDeviceId = captureDeviceId;
            _useLoopbackCapture = useLoopbackCapture;
            _bufferLatencyMs = Math.Clamp(bufferLatencyMs, 20, 200);
            _enumerator = new MMDeviceEnumerator();

            try
            {
                var captureDevice = _enumerator.GetDevice(captureDeviceId);
                _capture = new SourceCapture(captureDevice, useLoopbackCapture);
                _captureSampleRate = _capture.WaveFormat.SampleRate;

                var created = new SlotEntry[outputDeviceIds.Count];
                for (var i = 0; i < outputDeviceIds.Count; i++)
                    created[i] = CreateSlot(i, outputDeviceIds[i]);

                Volatile.Write(ref _slots, created);

                _capture.DataAvailable += OnCaptureDataAvailable;
                _capture.RecordingStopped += (_, args) =>
                {
                    if (args.Exception is not null && IsRunning)
                        DeviceLost?.Invoke(this, $"Capture device stopped: {args.Exception.Message}");
                };

                foreach (var slot in created)
                    slot.Branch?.Start();

                _capture.StartRecording();
                _telemetryTimer = new Timer(EmitTelemetry, null, 50, 50);
                IsRunning = true;

                EmitStatus(created);
            }
            catch (COMException ex) when ((uint)ex.HResult == 0x8889000F)
            {
                StopInternal();
                throw new InvalidOperationException(
                    "Your Bluetooth adapter couldn't run these wireless earpieces in stereo at the same time. " +
                    "Try reconnecting them, using fewer Bluetooth outputs, or mixing Bluetooth with wired/USB headsets.",
                    ex);
            }
            catch (COMException ex) when ((uint)ex.HResult == 0x88890004)
            {
                StopInternal();
                throw new InvalidOperationException(
                    "One of your audio devices was disconnected or reset by Windows. Click Refresh and try again.",
                    ex);
            }
            catch (COMException ex) when ((uint)ex.HResult == 0x88890008)
            {
                StopInternal();
                throw new InvalidOperationException(
                    "One of your audio devices is using a format Windows rejected. Switch it to 48 kHz stereo in Windows Sound Settings and retry.",
                    ex);
            }
            catch
            {
                StopInternal();
                throw;
            }
        }
    }

    /// <summary>
    /// Hot-attaches a new output slot while already streaming without interrupting existing listeners.
    /// </summary>
    public void AddOutput(string deviceId, double delayMs = 0, float volume = 1.0f, bool muted = false, float balance = 0f)
    {
        lock (_lifecycleLock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var current = Volatile.Read(ref _slots);
            if (!IsRunning || _enumerator is null) return;
            if (current.Length >= MaxOutputs)
                throw new InvalidOperationException($"At most {MaxOutputs} output devices are supported.");
            if (current.Any(s => string.Equals(s.DeviceId, deviceId, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException("That device is already active in another slot.");

            var idx = current.Length;
            _desiredDelayMs[idx] = Math.Clamp(delayMs, 0, 1500);
            _desiredVolume[idx] = Math.Clamp(volume, 0f, 1.5f);
            _desiredMuted[idx] = muted;
            _desiredBalance[idx] = Math.Clamp(balance, -1f, 1f);

            var entry = CreateSlot(idx, deviceId);
            entry.Branch?.Start();

            var updated = new SlotEntry[current.Length + 1];
            Array.Copy(current, updated, current.Length);
            updated[idx] = entry;
            Volatile.Write(ref _slots, updated);

            EmitStatus(updated);
        }
    }

    /// <summary>
    /// Hot-removes an output slot while already streaming without interrupting the remaining listeners.
    /// </summary>
    public void RemoveOutput(int index)
    {
        SlotEntry? removed = null;
        lock (_lifecycleLock)
        {
            var current = Volatile.Read(ref _slots);
            if (!IsRunning || (uint)index >= (uint)current.Length || current.Length <= 2) return;

            removed = current[index];
            var updated = new SlotEntry[current.Length - 1];
            var dst = 0;
            for (var i = 0; i < current.Length; i++)
            {
                if (i == index) continue;
                current[i].Label = SlotLabels[dst];
                updated[dst] = current[i];
                _desiredDelayMs[dst] = _desiredDelayMs[i];
                _desiredVolume[dst] = _desiredVolume[i];
                _desiredMuted[dst] = _desiredMuted[i];
                _desiredBalance[dst] = _desiredBalance[i];
                dst++;
            }

            Volatile.Write(ref _slots, updated);
            EmitStatus(updated);
        }

        removed?.Branch?.Dispose();
    }

    private SlotEntry CreateSlot(int index, string deviceId)
    {
        var label = index < SlotLabels.Length ? SlotLabels[index] : $"{index + 1}";
        var isBypassed = _useLoopbackCapture &&
                         string.Equals(_captureDeviceId, deviceId, StringComparison.OrdinalIgnoreCase);

        if (isBypassed)
            return new SlotEntry(label, deviceId, isBypassed: true, branch: null);

        var dev = _enumerator!.GetDevice(deviceId);
        var branch = new OutputBranch($"Earpiece {label}", dev, _captureSampleRate, _bufferLatencyMs)
        {
            Volume = _desiredVolume[index],
            Muted = _desiredMuted[index],
            Balance = _desiredBalance[index]
        };
        branch.DelayLine.DelayMs = _desiredDelayMs[index];
        var entry = new SlotEntry(label, deviceId, isBypassed: false, branch: branch);
        branch.PlaybackStopped += (_, args) => HandleBranchStopped(entry, args);
        return entry;
    }

    private void EmitStatus(SlotEntry[] slots)
    {
        var bypassed = slots.FirstOrDefault(s => s.IsBypassed);
        var modeNote = bypassed is not null ? $" (Mirror from {bypassed.Label})" : string.Empty;
        var backendParts = slots
            .Where(s => s.Branch is not null && s.Branch.Backend != "WASAPI")
            .Select(s => $"{s.Label}:{s.Branch!.Backend}")
            .ToList();
        var backendNote = backendParts.Count > 0 ? $" [{string.Join(", ", backendParts)}]" : string.Empty;
        StatusChanged?.Invoke(this, $"Streaming to {slots.Length} devices ({_captureSampleRate / 1000.0:0.#} kHz, {_bufferLatencyMs} ms){modeNote}{backendNote}");
    }

    public void Stop()
    {
        lock (_lifecycleLock)
        {
            if (!IsRunning) return;
            StopInternal();
            StatusChanged?.Invoke(this, "Stopped.");
        }
    }

    private void OnCaptureDataAvailable(object? sender, WaveInEventArgs e)
    {
        if (e.BytesRecorded <= 0 || _capture is null) return;

        var format = _capture.WaveFormat;
        var floatCount = AudioFormatConverter.ConvertToFloat(e.Buffer, e.BytesRecorded, format, ref _captureScratch);
        if (floatCount <= 0) return;

        var channels = Math.Max(1, format.Channels);
        var frames = floatCount / channels;
        var stereoCount = frames * 2;
        if (_stereoScratch.Length < stereoCount)
            _stereoScratch = new float[stereoCount];

        if (channels == 1)
        {
            for (var i = 0; i < frames; i++)
            {
                var s = _captureScratch[i];
                _stereoScratch[i * 2] = s;
                _stereoScratch[i * 2 + 1] = s;
            }
        }
        else if (channels == 2)
        {
            Array.Copy(_captureScratch, _stereoScratch, stereoCount);
        }
        else
        {
            for (var i = 0; i < frames; i++)
            {
                _stereoScratch[i * 2] = _captureScratch[i * channels];
                _stereoScratch[i * 2 + 1] = _captureScratch[i * channels + 1];
            }
        }

        var span = _stereoScratch.AsSpan(0, stereoCount);
        var slots = Volatile.Read(ref _slots);

        var anyBypassed = false;
        for (var i = 0; i < slots.Length; i++)
        {
            if (slots[i].IsBypassed) anyBypassed = true;
            else slots[i].Branch?.Write(span);
        }

        if (anyBypassed)
        {
            float peak = 0f;
            double sumSq = 0.0;
            for (var i = 0; i < stereoCount; i++)
            {
                var s = span[i];
                var abs = MathF.Abs(s);
                if (abs > peak) peak = abs;
                sumSq += s * s;
            }
            if (peak > Volatile.Read(ref _capturePeak)) Volatile.Write(ref _capturePeak, peak);
            Volatile.Write(ref _captureRms, stereoCount > 0 ? MathF.Sqrt((float)(sumSq / stereoCount)) : 0f);
        }
    }

    private void HandleBranchStopped(SlotEntry entry, StoppedEventArgs args)
    {
        if (args.Exception is not null && IsRunning)
            DeviceLost?.Invoke(this, $"Earpiece {entry.Label} disconnected: {args.Exception.Message}");
    }

    private void EmitTelemetry(object? state)
    {
        if (!IsRunning) return;
        var slots = Volatile.Read(ref _slots);
        if (slots.Length == 0) return;

        var anyBypassed = false;
        for (var i = 0; i < slots.Length; i++)
            if (slots[i].IsBypassed) anyBypassed = true;

        var capPeak = anyBypassed ? Interlocked.Exchange(ref _capturePeak, 0f) : 0f;
        var capRms = anyBypassed ? Volatile.Read(ref _captureRms) : 0f;

        var slotStats = new AudioSlotTelemetry[slots.Length];
        double maxDelay = 0;
        for (var i = 0; i < slots.Length; i++)
        {
            var entry = slots[i];
            if (entry.Branch is { } b)
            {
                slotStats[i] = new AudioSlotTelemetry(
                    Peak: b.ConsumePeak(),
                    Rms: b.ConsumeRms(),
                    BufferFillPercent: b.RingBuffer.FillPercent,
                    Dropouts: b.Dropouts,
                    Backend: b.Backend);
                if (_desiredDelayMs[i] > maxDelay) maxDelay = _desiredDelayMs[i];
            }
            else
            {
                slotStats[i] = new AudioSlotTelemetry(
                    Peak: capPeak,
                    Rms: capRms,
                    BufferFillPercent: 100,
                    Dropouts: 0,
                    Backend: "Mirror");
            }
        }

        var sA = slotStats[0];
        var sB = slotStats.Length > 1 ? slotStats[1] : sA;

        TelemetryUpdated?.Invoke(this, new AudioTelemetry(
            PeakA: sA.Peak,
            PeakB: sB.Peak,
            RmsA: sA.Rms,
            RmsB: sB.Rms,
            TotalAddedLatencyMs: _bufferLatencyMs + maxDelay,
            BufferFillPercentA: sA.BufferFillPercent,
            BufferFillPercentB: sB.BufferFillPercent,
            UnderrunsA: sA.Dropouts,
            UnderrunsB: sB.Dropouts,
            Slots: slotStats));
    }

    private void StopInternal()
    {
        IsRunning = false;

        _telemetryTimer?.Dispose();
        _telemetryTimer = null;

        if (_capture is not null)
        {
            _capture.DataAvailable -= OnCaptureDataAvailable;
            _capture.Dispose();
            _capture = null;
        }

        var oldSlots = Volatile.Read(ref _slots);
        Volatile.Write(ref _slots, []);
        foreach (var slot in oldSlots)
            slot.Branch?.Dispose();

        _enumerator?.Dispose();
        _enumerator = null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        lock (_lifecycleLock)
        {
            StopInternal();
        }
    }

    private sealed class SlotEntry(string label, string deviceId, bool isBypassed, OutputBranch? branch)
    {
        public string Label { get; set; } = label;
        public string DeviceId { get; } = deviceId;
        public bool IsBypassed { get; } = isBypassed;
        public OutputBranch? Branch { get; } = branch;
    }

    private sealed class OutputBranch : IDisposable
    {
        private const double MinReserveMs = 40;
        private const double ReserveShareOfLatency = 2.0 / 3;

        private readonly SteadyReader _reader;
        private readonly OpenedAudioOutput _output;
        private readonly BranchSampleProvider _sampleProvider;

        public LockFreeRingBuffer RingBuffer { get; }
        public DelayLineBuffer DelayLine { get; }
        public string Backend => _output.Backend;

        public float Volume { get => _sampleProvider.Volume; set => _sampleProvider.Volume = value; }
        public bool Muted { get => _sampleProvider.Muted; set => _sampleProvider.Muted = value; }
        public float Balance { get => _sampleProvider.Balance; set => _sampleProvider.Balance = value; }

        public event EventHandler<StoppedEventArgs>? PlaybackStopped;

        public OutputBranch(string label, MMDevice device, int sourceSampleRate, int latencyMs)
        {
            var ringSamples = Math.Max(48000, sourceSampleRate * 2 * 600 / 1000);
            RingBuffer = new LockFreeRingBuffer(ringSamples);
            DelayLine = new DelayLineBuffer(sourceSampleRate, 2, maxDelayMs: 1500.0);

            // Every earpiece holds the same reserve so all 2–4 stay in step with each other
            _reader = new SteadyReader(RingBuffer, sourceSampleRate, Math.Max(MinReserveMs, latencyMs * ReserveShareOfLatency));

            _sampleProvider = new BranchSampleProvider(sourceSampleRate, _reader, DelayLine);
            _output = AudioOutputFactory.Open(device, _sampleProvider, latencyMs);
            _output.PlaybackStopped += (s, e) => PlaybackStopped?.Invoke(s, e);
        }

        public long Dropouts => _reader.Dropouts;
        public void Write(ReadOnlySpan<float> samples) => _reader.Write(samples);
        public void Start() => _output.Play();
        public float ConsumePeak() => _sampleProvider.ConsumePeak();
        public float ConsumeRms() => _sampleProvider.ConsumeRms();

        public void Dispose()
        {
            _output.Dispose();
            _sampleProvider.Dispose();
        }
    }

    private sealed class BranchSampleProvider : ISampleProvider, IDisposable
    {
        private readonly SteadyReader _reader;
        private readonly DelayLineBuffer _delay;
        private float _peak;
        private float _rms;
        private int _mmcssRegistered;
        private IDisposable? _mmcssScope;

        public WaveFormat WaveFormat { get; }
        public float Volume { get; set; } = 1.0f;
        public bool Muted { get; set; }
        public float Balance { get; set; }

        public BranchSampleProvider(int sampleRate, SteadyReader reader, DelayLineBuffer delay)
        {
            WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, 2);
            _reader = reader;
            _delay = delay;
        }

        public float ConsumePeak() => Interlocked.Exchange(ref _peak, 0f);
        public float ConsumeRms() => Volatile.Read(ref _rms);

        public int Read(float[] buffer, int offset, int count)
        {
            if (Interlocked.Exchange(ref _mmcssRegistered, 1) == 0)
                _mmcssScope = MmcssHelper.EnterProAudio();

            var span = buffer.AsSpan(offset, count);
            _reader.Read(span);
            _delay.ProcessInPlace(span, count);

            var gain = Muted ? 0f : Volume;
            var leftGain = gain * (Balance > 0f ? 1f - Balance : 1f);
            var rightGain = gain * (Balance < 0f ? 1f + Balance : 1f);

            float peak = 0f;
            double sumSq = 0.0;

            for (var i = 0; i < count; i += 2)
            {
                var l = SoftLimiter.Process(span[i] * leftGain);
                span[i] = l;
                var al = MathF.Abs(l);
                if (al > peak) peak = al;
                sumSq += l * l;

                if (i + 1 < count)
                {
                    var r = SoftLimiter.Process(span[i + 1] * rightGain);
                    span[i + 1] = r;
                    var ar = MathF.Abs(r);
                    if (ar > peak) peak = ar;
                    sumSq += r * r;
                }
            }

            var currentPeak = Volatile.Read(ref _peak);
            if (peak > currentPeak) Volatile.Write(ref _peak, peak);
            Volatile.Write(ref _rms, count > 0 ? MathF.Sqrt((float)(sumSq / count)) : 0f);

            return count;
        }

        public void Dispose()
        {
            Interlocked.Exchange(ref _mmcssScope, null)?.Dispose();
        }
    }
}
