using System.Runtime.InteropServices;
using System.Text;
using NirSync.Core.Models;

namespace NirSync.Core.Services;

/// <summary>
/// Builds a privacy-safe markdown diagnostic report for GitHub compatibility issues.
/// </summary>
public static class DiagnosticReportBuilder
{
    public static string Build(
        AudioDeviceInfo? capture,
        AudioDeviceInfo? deviceA,
        AudioDeviceInfo? deviceB,
        AudioDeviceInfo? mic,
        SyncResult? lastSync,
        AudioTelemetry? telemetry,
        double? driftPpm = null)
    {
        var sb = new StringBuilder();
        sb.AppendLine("## NirSync Diagnostic Report");
        sb.AppendLine($"- **Generated (UTC):** {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine($"- **OS:** {RuntimeInformation.OSDescription} ({RuntimeInformation.OSArchitecture})");
        sb.AppendLine($"- **Runtime:** {RuntimeInformation.FrameworkDescription}");
        sb.AppendLine();
        sb.AppendLine("### Selected Devices");
        sb.AppendLine($"- **Capture:** {FormatDevice(capture)}");
        sb.AppendLine($"- **Earpiece A:** {FormatDevice(deviceA)}");
        sb.AppendLine($"- **Earpiece B:** {FormatDevice(deviceB)}");
        sb.AppendLine($"- **Sync Mic:** {FormatDevice(mic)}");

        if (deviceA is not null && deviceB is not null &&
            deviceA.SampleRate > 0 && deviceB.SampleRate > 0 &&
            deviceA.SampleRate != deviceB.SampleRate)
        {
            sb.AppendLine($"- **Sample Rate Note:** Mismatch detected ({deviceA.SampleRate} Hz vs {deviceB.SampleRate} Hz) — resampling active.");
        }

        if (lastSync is not null)
        {
            sb.AppendLine();
            sb.AppendLine("### Last Auto-Sync");
            sb.AppendLine($"- **Success:** {lastSync.Success}");
            sb.AppendLine($"- **Measured Skew:** {lastSync.MeasuredSkewMs:F1} ms ({lastSync.FasterDevice} faster)");
            sb.AppendLine($"- **Applied Delay:** A = +{lastSync.DelayAMs:F1} ms, B = +{lastSync.DelayBMs:F1} ms");
            sb.AppendLine($"- **SNR:** A = {lastSync.SnrADb:F1} dB ({lastSync.ValidTrialsA} valid), B = {lastSync.SnrBDb:F1} dB ({lastSync.ValidTrialsB} valid)");
            sb.AppendLine($"- **Ambient Noise:** {lastSync.AmbientNoiseDb:F1} dBFS");
        }

        if (telemetry is { } t)
        {
            sb.AppendLine();
            sb.AppendLine("### Engine Health");
            sb.AppendLine($"- **Added Latency:** {t.TotalAddedLatencyMs:F1} ms");
            sb.AppendLine($"- **Buffer Fill:** A = {t.BufferFillPercentA:F0}%, B = {t.BufferFillPercentB:F0}%");
            sb.AppendLine($"- **Underruns:** A = {t.UnderrunsA}, B = {t.UnderrunsB}");
        }

        if (driftPpm is { } ppm)
        {
            sb.AppendLine($"- **Estimated Clock Drift:** {ppm:F1} ppm ({ppm * 0.06:F2} ms/min)");
        }

        return sb.ToString();
    }

    private static string FormatDevice(AudioDeviceInfo? device)
    {
        if (device is null) return "Not selected";
        var rate = device.SampleRate > 0 ? $"{device.SampleRate} Hz / {device.Channels}ch" : "unknown format";
        var flags = new List<string>();
        if (device.IsBluetooth) flags.Add("Bluetooth");
        if (device.IsLikelyHandsFree) flags.Add("HFP warning");
        if (device.IsVirtualCable) flags.Add("Virtual");
        var extra = flags.Count > 0 ? $", {string.Join(", ", flags)}" : string.Empty;
        return $"{device.Name} ({rate}{extra})";
    }
}
