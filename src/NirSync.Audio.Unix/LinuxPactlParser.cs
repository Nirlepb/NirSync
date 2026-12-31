using System.Text.Json;
using NirSync.Core.Models;

namespace NirSync.Audio.Unix;

/// <summary>
/// Parses PipeWire / PulseAudio device lists from `pactl` (both JSON and short text fallback).
/// </summary>
public static class LinuxPactlParser
{
    public static IReadOnlyList<AudioDeviceInfo> ParseJson(
        string json,
        AudioDeviceFlow flow,
        string? defaultName)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];

        var list = new List<AudioDeviceInfo>();
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return [];

            foreach (var item in doc.RootElement.EnumerateArray())
            {
                var id = GetString(item, "name");
                if (string.IsNullOrWhiteSpace(id)) continue;

                // Skip internal monitor capture sources when listing microphones
                if (flow == AudioDeviceFlow.Capture && id.EndsWith(".monitor", StringComparison.OrdinalIgnoreCase))
                    continue;

                // Skip NirSync's own combined virtual sink from the selectable output list
                if (flow == AudioDeviceFlow.Render && id.StartsWith("NirSync_", StringComparison.OrdinalIgnoreCase))
                    continue;

                var description = GetString(item, "description") ?? id;
                var sampleSpec = GetString(item, "sample_specification") ?? string.Empty;
                var (sampleRate, channels) = ParseSampleSpec(sampleSpec);

                var isBt = id.Contains("bluez", StringComparison.OrdinalIgnoreCase) ||
                           description.Contains("bluetooth", StringComparison.OrdinalIgnoreCase);
                var isHfp = id.Contains("headset-head-unit", StringComparison.OrdinalIgnoreCase) ||
                            id.Contains("hfp", StringComparison.OrdinalIgnoreCase) ||
                            id.Contains("hsp", StringComparison.OrdinalIgnoreCase) ||
                            description.Contains("handsfree", StringComparison.OrdinalIgnoreCase) ||
                            description.Contains("hands-free", StringComparison.OrdinalIgnoreCase) ||
                            (isBt && (sampleRate > 0 && sampleRate <= 16000 || channels == 1));
                var isVirtual = id.Contains("combine", StringComparison.OrdinalIgnoreCase) ||
                                id.Contains("null", StringComparison.OrdinalIgnoreCase) ||
                                description.Contains("virtual", StringComparison.OrdinalIgnoreCase);
                var connectionType = isVirtual
                    ? "Virtual"
                    : isBt
                        ? "Bluetooth"
                        : id.Contains("usb", StringComparison.OrdinalIgnoreCase)
                            ? "USB"
                            : id.Contains("hdmi", StringComparison.OrdinalIgnoreCase)
                                ? "HDMI / Display"
                                : "Wired / Built-in";

                list.Add(new AudioDeviceInfo
                {
                    Id = id,
                    Name = description,
                    Flow = flow,
                    SampleRate = sampleRate > 0 ? sampleRate : 48000,
                    Channels = channels > 0 ? channels : 2,
                    IsDefault = !string.IsNullOrEmpty(defaultName) &&
                                string.Equals(id, defaultName.Trim(), StringComparison.OrdinalIgnoreCase),
                    IsBluetooth = isBt,
                    IsLikelyHandsFree = isHfp,
                    IsVirtualCable = isVirtual,
                    ConnectionType = connectionType
                });
            }
        }
        catch
        {
            return [];
        }

        return list
            .OrderByDescending(d => d.IsDefault)
            .ThenBy(d => d.IsLikelyHandsFree)
            .ThenBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static IReadOnlyList<AudioDeviceInfo> ParseShortList(
        string text,
        AudioDeviceFlow flow,
        string? defaultName)
    {
        if (string.IsNullOrWhiteSpace(text)) return [];

        var list = new List<AudioDeviceInfo>();
        foreach (var rawLine in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var cols = rawLine.Trim().Split('\t');
            if (cols.Length < 2) continue;

            var id = cols[1].Trim();
            if (string.IsNullOrEmpty(id)) continue;
            if (flow == AudioDeviceFlow.Capture && id.EndsWith(".monitor", StringComparison.OrdinalIgnoreCase)) continue;
            if (flow == AudioDeviceFlow.Render && id.StartsWith("NirSync_", StringComparison.OrdinalIgnoreCase)) continue;

            var spec = cols.Length >= 4 ? cols[3] : string.Empty;
            var (rate, ch) = ParseSampleSpec(spec);
            var isBt = id.Contains("bluez", StringComparison.OrdinalIgnoreCase);
            var isHfp = id.Contains("hfp", StringComparison.OrdinalIgnoreCase) ||
                        id.Contains("hsp", StringComparison.OrdinalIgnoreCase) ||
                        id.Contains("headset-head-unit", StringComparison.OrdinalIgnoreCase) ||
                        (isBt && rate > 0 && rate <= 16000);

            list.Add(new AudioDeviceInfo
            {
                Id = id,
                Name = HumanizeSinkName(id),
                Flow = flow,
                SampleRate = rate > 0 ? rate : 48000,
                Channels = ch > 0 ? ch : 2,
                IsDefault = string.Equals(id, defaultName?.Trim(), StringComparison.OrdinalIgnoreCase),
                IsBluetooth = isBt,
                IsLikelyHandsFree = isHfp,
                ConnectionType = isBt ? "Bluetooth" : id.Contains("usb", StringComparison.OrdinalIgnoreCase) ? "USB" : "Wired / Built-in"
            });
        }

        return list;
    }

    public static (int SampleRate, int Channels) ParseSampleSpec(string spec)
    {
        var rate = 0;
        var ch = 0;
        if (string.IsNullOrWhiteSpace(spec)) return (rate, ch);

        foreach (var token in spec.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (token.EndsWith("Hz", StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(token[..^2], out var parsedRate))
            {
                rate = parsedRate;
            }
            else if (token.EndsWith("ch", StringComparison.OrdinalIgnoreCase) &&
                     int.TryParse(token[..^2], out var parsedCh))
            {
                ch = parsedCh;
            }
        }
        return (rate, ch);
    }

    private static string HumanizeSinkName(string sinkId)
    {
        var cleaned = sinkId
            .Replace("bluez_output.", "Bluetooth ")
            .Replace("alsa_output.", string.Empty)
            .Replace("_", " ");
        return cleaned.Length > 48 ? cleaned[..48] : cleaned;
    }

    private static string? GetString(JsonElement element, string prop)
        => element.TryGetProperty(prop, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
}
