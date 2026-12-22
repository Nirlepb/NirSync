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

    private static async Task<DelayEstimate> RunSingleChirpTrialAsync(
        MMDevice outputDevice,
        MMDevice micDevice,
        CancellationToken cancellationToken)
    {
        var recTask = RecordMonoAsync(micDevice, RecordWindowMs, cancellationToken);
        await Task.Delay(PreChirpSilenceMs, cancellationToken).ConfigureAwait(false);

        var outRate = 48000;
        try { outRate = outputDevice.AudioClient.MixFormat.SampleRate; } catch { }
        var playChirp = ChirpGenerator.GenerateLogChirp(outRate, amplitude: 0.72f);

        // Play mono chirp duplicated to stereo
        var stereo = new float[playChirp.Length * 2];
        for (var i = 0; i < playChirp.Length; i++)
        {
            stereo[i * 2] = playChirp[i];
            stereo[i * 2 + 1] = playChirp[i];
        }

        using var outStream = new WasapiOut(outputDevice, AudioClientShareMode.Shared, useEventSync: true, latency: 40);
        outStream.Init(new FloatArraySampleProvider(stereo, outRate, 2));
        outStream.Play();

        var recorded = await recTask.ConfigureAwait(false);
        try { outStream.Stop(); } catch { }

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
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        capture.DataAvailable += (_, e) =>
        {
            var raw = DecodeToFloat(e.Buffer, e.BytesRecorded, fmt);
            for (var i = 0; i + channels <= raw.Length; i += channels)
            {
                float sum = 0f;
                for (var c = 0; c < channels; c++)
                    sum += raw[i + c];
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

    private static float[] DecodeToFloat(byte[] buffer, int bytesRecorded, WaveFormat fmt)
    {
        if (fmt.Encoding == WaveFormatEncoding.IeeeFloat && fmt.BitsPerSample == 32)
        {
            var arr = new float[bytesRecorded / 4];
            Buffer.BlockCopy(buffer, 0, arr, 0, arr.Length * 4);
            return arr;
        }
        if (fmt.Encoding == WaveFormatEncoding.Pcm && fmt.BitsPerSample == 16)
        {
            var count = bytesRecorded / 2;
            var arr = new float[count];
            for (var i = 0; i < count; i++)
                arr[i] = BitConverter.ToInt16(buffer, i * 2) / 32768f;
            return arr;
        }
        return [];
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
        try { rate = device.AudioClient.MixFormat.SampleRate; } catch { }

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

        using var outStream = new WasapiOut(device, AudioClientShareMode.Shared, useEventSync: true, latency: 40);
        outStream.Init(new FloatArraySampleProvider(stereo, rate, 2));
        outStream.Play();
        await Task.Delay(durationMs + 100, cancellationToken).ConfigureAwait(false);
        try { outStream.Stop(); } catch { }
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
