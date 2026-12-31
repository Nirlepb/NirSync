using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using NirSync.Core.Interfaces;
using NirSync.Core.Models;
using NirSync.Sync;

namespace NirSync.Audio;

/// <summary>
/// Executes acoustic auto-sync by playing Hann-windowed log chirps on each earpiece
/// one at a time, recording through the laptop microphone, and running FFT correlation.
/// </summary>
public sealed class CalibrationRunner : ISyncService
{
    private const int RecordWindowMs = 1100;
    private const int PreChirpSilenceMs = 60;
    private const double MinSnrDb = 9.0;

    public async Task<SyncResult> RunCalibrationAsync(
        string deviceAId,
        string deviceBId,
        string micDeviceId,
        int trialsPerDevice = 4,
        IProgress<CalibrationProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (string.Equals(deviceAId, deviceBId, StringComparison.OrdinalIgnoreCase))
            return SyncResult.Failed("Please select two different output devices before calibrating.");

        trialsPerDevice = Math.Clamp(trialsPerDevice, 2, 7);

        using var enumerator = new MMDeviceEnumerator();
        MMDevice devA, devB, mic;
        try
        {
            devA = enumerator.GetDevice(deviceAId);
            devB = enumerator.GetDevice(deviceBId);
            mic = enumerator.GetDevice(micDeviceId);
        }
        catch (Exception ex)
        {
            return SyncResult.Failed($"Could not open selected audio devices: {ex.Message}");
        }

        using (devA)
        using (devB)
        using (mic)
        {
            // Guard against Bluetooth HFP mic trap
            if (AudioDeviceClassifier.IsLikelyHandsFree(mic.FriendlyName) ||
                AudioDeviceClassifier.IsLikelyBluetooth(mic.FriendlyName))
            {
                return SyncResult.Failed(
                    $"Selected mic '{mic.FriendlyName}' looks like a Bluetooth/HFP mic. " +
                    "Opening it switches headphones into low-quality mono call mode. Please choose your laptop's built-in microphone.");
            }

            // 1. Measure ambient noise floor
            progress?.Report(new CalibrationProgress(
                CalibrationStage.MeasuringNoise,
                "Checking room noise floor — stay quiet for a moment…",
                0.08));

            var ambientSamples = await RecordMonoAsync(mic, 500, cancellationToken).ConfigureAwait(false);
            var ambientDb = DelayEstimator.ComputeRmsDb(ambientSamples.Samples);
            if (ambientDb > -28.0)
            {
                progress?.Report(new CalibrationProgress(
                    CalibrationStage.MeasuringNoise,
                    $"Room is fairly loud ({ambientDb:F1} dBFS). Hold earpieces close to the mic.",
                    0.12,
                    ambientDb));
            }

            // 2. Measure Earpiece A
            var trialsA = new List<DelayEstimate>(trialsPerDevice);
            for (var i = 0; i < trialsPerDevice; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                progress?.Report(new CalibrationProgress(
                    CalibrationStage.MeasuringDeviceA,
                    $"Hold Earpiece A near laptop mic — chirp {i + 1}/{trialsPerDevice}…",
                    0.15 + 0.35 * (i / (double)trialsPerDevice),
                    ambientDb));

                var est = await RunSingleChirpTrialAsync(devA, mic, cancellationToken).ConfigureAwait(false);
                trialsA.Add(est);

                progress?.Report(new CalibrationProgress(
                    CalibrationStage.MeasuringDeviceA,
                    $"Earpiece A chirp {i + 1}/{trialsPerDevice}: {est.DelayMs:F1} ms (SNR {est.SnrDb:F1} dB)",
                    0.15 + 0.35 * ((i + 1) / (double)trialsPerDevice),
                    ambientDb,
                    est.SnrDb));

                await Task.Delay(250, cancellationToken).ConfigureAwait(false);
            }

            // Short hand-off pause so user can move Earpiece B next to the mic
            progress?.Report(new CalibrationProgress(
                CalibrationStage.MeasuringDeviceB,
                "Great! Now hold Earpiece B near the laptop mic…",
                0.52,
                ambientDb));
            await Task.Delay(1800, cancellationToken).ConfigureAwait(false);

            // 3. Measure Earpiece B
            var trialsB = new List<DelayEstimate>(trialsPerDevice);
            for (var i = 0; i < trialsPerDevice; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                progress?.Report(new CalibrationProgress(
                    CalibrationStage.MeasuringDeviceB,
                    $"Hold Earpiece B near laptop mic — chirp {i + 1}/{trialsPerDevice}…",
                    0.55 + 0.35 * (i / (double)trialsPerDevice),
                    ambientDb));

                var est = await RunSingleChirpTrialAsync(devB, mic, cancellationToken).ConfigureAwait(false);
                trialsB.Add(est);

                progress?.Report(new CalibrationProgress(
                    CalibrationStage.MeasuringDeviceB,
                    $"Earpiece B chirp {i + 1}/{trialsPerDevice}: {est.DelayMs:F1} ms (SNR {est.SnrDb:F1} dB)",
                    0.55 + 0.35 * ((i + 1) / (double)trialsPerDevice),
                    ambientDb,
                    est.SnrDb));

                await Task.Delay(250, cancellationToken).ConfigureAwait(false);
            }

            // 4. Aggregate & compute correction
            progress?.Report(new CalibrationProgress(
                CalibrationStage.Computing,
                "Calculating optimal delay…",
                0.95,
                ambientDb));

            var result = CalibrationMath.ComputeSyncResult(trialsA, trialsB, ambientDb, MinSnrDb);

            progress?.Report(new CalibrationProgress(
                result.Success ? CalibrationStage.Completed : CalibrationStage.Failed,
                result.Message,
                1.0,
                ambientDb));

            return result;
        }
    }

    public async Task<MultiSyncResult> RunMultiCalibrationAsync(
        IReadOnlyList<string> deviceIds,
        string micDeviceId,
        int trialsPerDevice = 4,
        IProgress<CalibrationProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (deviceIds.Count < 2)
            return MultiSyncResult.Failed("Please select at least 2 different output devices before calibrating.");

        var distinct = new HashSet<string>(deviceIds, StringComparer.OrdinalIgnoreCase);
        if (distinct.Count != deviceIds.Count)
            return MultiSyncResult.Failed("Each earpiece slot must use a different output device.");

        trialsPerDevice = Math.Clamp(trialsPerDevice, 2, 7);
        string[] labels = ["A", "B", "C", "D"];
        var count = deviceIds.Count;

        using var enumerator = new MMDeviceEnumerator();
        var outputs = new List<MMDevice>(count);
        MMDevice mic;
        try
        {
            foreach (var id in deviceIds)
                outputs.Add(enumerator.GetDevice(id));
            mic = enumerator.GetDevice(micDeviceId);
        }
        catch (Exception ex)
        {
            foreach (var d in outputs) d.Dispose();
            return MultiSyncResult.Failed($"Could not open selected audio devices: {ex.Message}");
        }

        using (mic)
        {
            try
            {
                if (AudioDeviceClassifier.IsLikelyHandsFree(mic.FriendlyName) ||
                    AudioDeviceClassifier.IsLikelyBluetooth(mic.FriendlyName))
                {
                    return MultiSyncResult.Failed(
                        $"Selected mic '{mic.FriendlyName}' looks like a Bluetooth/HFP mic. " +
                        "Please choose your laptop's built-in microphone.");
                }

                // 1. Noise floor check
                progress?.Report(new CalibrationProgress(
                    CalibrationStage.MeasuringNoise,
                    "Checking room noise floor — stay quiet for a moment…",
                    0.06,
                    DeviceCount: count));

                var ambientSamples = await RecordMonoAsync(mic, 500, cancellationToken).ConfigureAwait(false);
                var ambientDb = DelayEstimator.ComputeRmsDb(ambientSamples.Samples);

                // 2. Measure each earpiece sequentially
                var allTrials = new List<IReadOnlyList<DelayEstimate>>(count);
                var spanPerDevice = 0.84 / count;

                for (var idx = 0; idx < count; idx++)
                {
                    var label = idx < labels.Length ? labels[idx] : $"{idx + 1}";
                    var baseFrac = 0.10 + idx * spanPerDevice;

                    if (idx > 0)
                    {
                        progress?.Report(new CalibrationProgress(
                            CalibrationStage.MeasuringDevice,
                            $"Great! Now hold Earpiece {label} near the laptop mic…",
                            baseFrac,
                            ambientDb,
                            DeviceIndex: idx,
                            DeviceCount: count));
                        await Task.Delay(1800, cancellationToken).ConfigureAwait(false);
                    }

                    var trials = new List<DelayEstimate>(trialsPerDevice);
                    for (var t = 0; t < trialsPerDevice; t++)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        progress?.Report(new CalibrationProgress(
                            CalibrationStage.MeasuringDevice,
                            $"Hold Earpiece {label} near laptop mic — chirp {t + 1}/{trialsPerDevice}…",
                            baseFrac + spanPerDevice * (t / (double)trialsPerDevice),
                            ambientDb,
                            DeviceIndex: idx,
                            DeviceCount: count));

                        var est = await RunSingleChirpTrialAsync(outputs[idx], mic, cancellationToken).ConfigureAwait(false);
                        trials.Add(est);

                        progress?.Report(new CalibrationProgress(
                            CalibrationStage.MeasuringDevice,
                            $"Earpiece {label} chirp {t + 1}/{trialsPerDevice}: {est.DelayMs:F1} ms (SNR {est.SnrDb:F1} dB)",
                            baseFrac + spanPerDevice * ((t + 1) / (double)trialsPerDevice),
                            ambientDb,
                            est.SnrDb,
                            DeviceIndex: idx,
                            DeviceCount: count));

                        await Task.Delay(250, cancellationToken).ConfigureAwait(false);
                    }

                    allTrials.Add(trials);
                }

                // 3. Compute delays relative to the slowest device
                progress?.Report(new CalibrationProgress(
                    CalibrationStage.Computing,
                    "Calculating optimal delays…",
                    0.96,
                    ambientDb,
                    DeviceCount: count));

                var result = CalibrationMath.ComputeMultiSyncResult(allTrials, ambientDb, MinSnrDb);

                progress?.Report(new CalibrationProgress(
                    result.Success ? CalibrationStage.Completed : CalibrationStage.Failed,
                    result.Message,
                    1.0,
                    ambientDb,
                    DeviceCount: count));

                return result;
            }
            finally
            {
                foreach (var d in outputs) d.Dispose();
            }
        }
    }

    private static async Task<DelayEstimate> RunSingleChirpTrialAsync(
        MMDevice outputDevice,
        MMDevice micDevice,
        CancellationToken cancellationToken)
    {
        var recTask = RecordMonoAsync(micDevice, RecordWindowMs, cancellationToken);
        await Task.Delay(PreChirpSilenceMs, cancellationToken).ConfigureAwait(false);

        var outRate = 48000;
        try
        {
            using var client = outputDevice.AudioClient;
            outRate = client.MixFormat.SampleRate;
        }
        catch { }
        var playChirp = ChirpGenerator.GenerateLogChirp(outRate, amplitude: 0.72f);

        // Play mono chirp duplicated to stereo
        var stereo = new float[playChirp.Length * 2];
        for (var i = 0; i < playChirp.Length; i++)
        {
            stereo[i * 2] = playChirp[i];
            stereo[i * 2 + 1] = playChirp[i];
        }

        using var outStream = AudioOutputFactory.Open(outputDevice, new FloatArraySampleProvider(stereo, outRate, 2), latencyMs: 40);
        outStream.Play();

        var recorded = await recTask.ConfigureAwait(false);

        // Reference chirp MUST match the microphone's sample rate for exact lag math
        var refChirp = ChirpGenerator.GenerateLogChirp(recorded.SampleRate, amplitude: 0.72f);
        var estimate = DelayEstimator.Estimate(recorded.Samples, refChirp, recorded.SampleRate, maxExpectedDelayMs: 900);

        return estimate;
    }

    private static async Task<(float[] Samples, int SampleRate)> RecordMonoAsync(
        MMDevice micDevice,
        int durationMs,
        CancellationToken cancellationToken)
    {
        var samples = new List<float>();
        var capture = new WasapiCapture(micDevice);
        var fmt = capture.WaveFormat;
        var sampleRate = fmt.SampleRate;
        var channels = Math.Max(1, fmt.Channels);
        var scratch = Array.Empty<float>();
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        capture.DataAvailable += (_, e) =>
        {
            var count = AudioFormatConverter.ConvertToFloat(e.Buffer, e.BytesRecorded, fmt, ref scratch);
            for (var i = 0; i + channels <= count; i += channels)
            {
                float sum = 0f;
                for (var c = 0; c < channels; c++)
                    sum += scratch[i + c];
                samples.Add(sum / channels);
            }
        };
        capture.RecordingStopped += (_, _) => done.TrySetResult();

        using (capture)
        {
            capture.StartRecording();
            try
            {
                await Task.Delay(durationMs, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                try { capture.StopRecording(); } catch { }
            }
            await Task.WhenAny(done.Task, Task.Delay(400, CancellationToken.None)).ConfigureAwait(false);
        }

        return (samples.ToArray(), sampleRate);
    }

    /// <summary>
    /// Plays a gentle, Hann-tapered sine chime on the specified output device for quick ear checks.
    /// </summary>
    public static async Task PlayTestToneAsync(
        string outputDeviceId,
        double frequencyHz = 440.0,
        int durationMs = 450,
        float amplitude = 0.22f,
        CancellationToken cancellationToken = default)
    {
        using var enumerator = new MMDeviceEnumerator();
        using var device = enumerator.GetDevice(outputDeviceId);
        var rate = 48000;
        try
        {
            using var client = device.AudioClient;
            rate = client.MixFormat.SampleRate;
        }
        catch { }

        var frames = Math.Max(64, (int)Math.Round(rate * durationMs / 1000.0));
        var fade = Math.Max(32, frames / 8);
        var stereo = new float[frames * 2];
        for (var i = 0; i < frames; i++)
        {
            double w = 1.0;
            if (i < fade) w = 0.5 * (1.0 - Math.Cos(Math.PI * i / fade));
            else if (i >= frames - fade) w = 0.5 * (1.0 - Math.Cos(Math.PI * (frames - 1 - i) / fade));
            var s = (float)(Math.Sin(2.0 * Math.PI * frequencyHz * i / rate) * w * amplitude);
            stereo[i * 2] = s;
            stereo[i * 2 + 1] = s;
        }

        using var outStream = AudioOutputFactory.Open(device, new FloatArraySampleProvider(stereo, rate, 2), latencyMs: 40);
        outStream.Play();
        await Task.Delay(durationMs + 120, cancellationToken).ConfigureAwait(false);
    }

    private sealed class FloatArraySampleProvider(float[] data, int sampleRate, int channels) : ISampleProvider
    {
        private int _position;
        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, channels);

        public int Read(float[] buffer, int offset, int count)
        {
            var remaining = data.Length - _position;
            if (remaining <= 0) return 0;
            var toCopy = Math.Min(remaining, count);
            Array.Copy(data, _position, buffer, offset, toCopy);
            _position += toCopy;
            return toCopy;
        }
    }
}
