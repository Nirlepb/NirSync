using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace NirSync.Audio;

/// <summary>
/// Opens an audio output device with automatic driver fallback so any brand of Bluetooth,
/// USB DAC, wired, or HDMI device works reliably on Windows 10/11:
///   1. WASAPI Shared (event-driven, lowest jitter)
///   2. WASAPI Shared (timer-driven, works on drivers that drop event signals)
///   3. WASAPI Shared (timer-driven, safer 100 ms+ buffer)
///   4. WinMM WaveOutEvent (legacy fallback for stubborn Bluetooth/USB drivers)
/// </summary>
public sealed class OpenedAudioOutput : IDisposable
{
    public required IWavePlayer Player { get; init; }
    public required string Backend { get; init; }

    public event EventHandler<StoppedEventArgs>? PlaybackStopped
    {
        add => Player.PlaybackStopped += value;
        remove => Player.PlaybackStopped -= value;
    }

    public void Play() => Player.Play();

    public void Dispose()
    {
        try { Player.Stop(); } catch { }
        Player.Dispose();
    }
}

public static class AudioOutputFactory
{
    public static OpenedAudioOutput Open(MMDevice device, ISampleProvider source, int latencyMs)
    {
        var targetRate = source.WaveFormat.SampleRate;
        try
        {
            using var client = device.AudioClient;
            targetRate = client.MixFormat.SampleRate;
        }
        catch
        {
            // Keep source sample rate when MixFormat query isn't available
        }

        ISampleProvider pipeline = (targetRate != source.WaveFormat.SampleRate && targetRate > 0)
            ? new WdlResamplingSampleProvider(source, targetRate)
            : source;

        var safeLatency = Math.Clamp(latencyMs, 20, 200);
        var highLatency = Math.Max(safeLatency, 100);
        Exception? lastError = null;

        // Tier 1: WASAPI event-driven (best jitter/sync accuracy)
        var opened = TryWasapi(device, pipeline, useEventSync: true, safeLatency, "WASAPI", ref lastError);
        if (opened is not null) return opened;

        // Tier 2: WASAPI timer-driven (fixes drivers without event sync)
        opened = TryWasapi(device, pipeline, useEventSync: false, safeLatency, "WASAPI Poll", ref lastError);
        if (opened is not null) return opened;

        // Tier 3: WASAPI timer-driven with safer buffer (fixes picky USB/BT drivers)
        if (highLatency > safeLatency)
        {
            opened = TryWasapi(device, pipeline, useEventSync: false, highLatency, "WASAPI Safe", ref lastError);
            if (opened is not null) return opened;
        }

        // Tier 4: WinMM WaveOutEvent fallback (rescues some drivers rejecting a 2nd WASAPI stream)
        opened = TryWaveOut(device.FriendlyName, pipeline, highLatency, ref lastError);
        if (opened is not null) return opened;

        throw lastError ?? new InvalidOperationException($"Could not open output device '{device.FriendlyName}'.");
    }

    private static OpenedAudioOutput? TryWasapi(
        MMDevice device,
        ISampleProvider pipeline,
        bool useEventSync,
        int latencyMs,
        string label,
        ref Exception? lastError)
    {
        WasapiOut? player = null;
        try
        {
            player = new WasapiOut(device, AudioClientShareMode.Shared, useEventSync, latencyMs);
            player.Init(pipeline);
            return new OpenedAudioOutput { Player = player, Backend = label };
        }
        catch (Exception ex)
        {
            lastError = ex;
            try { player?.Dispose(); } catch { }
            return null;
        }
    }

    private static OpenedAudioOutput? TryWaveOut(
        string friendlyName,
        ISampleProvider pipeline,
        int latencyMs,
        ref Exception? lastError)
    {
        var devIndex = FindWaveOutDeviceNumber(friendlyName);
        if (devIndex < 0) return null;

        WaveOutEvent? waveOut = null;
        try
        {
            waveOut = new WaveOutEvent
            {
                DeviceNumber = devIndex,
                DesiredLatency = Math.Max(latencyMs, 100),
                NumberOfBuffers = 3
            };
            // Convert IEEE float to 16-bit PCM for maximum WinMM driver compatibility
            waveOut.Init(new SampleToWaveProvider16(pipeline));
            return new OpenedAudioOutput { Player = waveOut, Backend = "WaveOut" };
        }
        catch (Exception ex)
        {
            lastError = ex;
            try { waveOut?.Dispose(); } catch { }
            return null;
        }
    }

    /// <summary>
    /// Matches a WASAPI FriendlyName (e.g. "Headphones (realme Buds Q2 Neo)") against WinMM's
    /// 31-character truncated ProductName safely.
    /// </summary>
    public static int FindWaveOutDeviceNumber(string wasapiFriendlyName)
    {
        if (string.IsNullOrWhiteSpace(wasapiFriendlyName)) return -1;

        var prefix = wasapiFriendlyName.Length > 31
            ? wasapiFriendlyName[..31]
            : wasapiFriendlyName;

        try
        {
            var count = WaveOut.DeviceCount;
            // Exact prefix match first (WinMM truncates ProductName at 31 chars)
            for (var i = 0; i < count; i++)
            {
                var name = WaveOut.GetCapabilities(i).ProductName;
                if (string.Equals(name, prefix, StringComparison.OrdinalIgnoreCase))
                    return i;
            }

            // Fallback: match hardware name inside parentheses
            var open = wasapiFriendlyName.IndexOf('(');
            var close = wasapiFriendlyName.LastIndexOf(')');
            if (open >= 0 && close > open + 1)
            {
                var hw = wasapiFriendlyName[(open + 1)..close].Trim();
                for (var i = 0; i < count; i++)
                {
                    var name = WaveOut.GetCapabilities(i).ProductName;
                    if (!string.IsNullOrWhiteSpace(name) &&
                        (name.Contains(hw, StringComparison.OrdinalIgnoreCase) ||
                         hw.StartsWith(name.TrimStart(' ', '('), StringComparison.OrdinalIgnoreCase)))
                    {
                        return i;
                    }
                }
            }
        }
        catch
        {
            // Ignore WinMM enumeration errors
        }

        return -1;
    }
}
