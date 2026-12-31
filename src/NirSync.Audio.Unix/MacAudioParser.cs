using System.Text.Json;
using NirSync.Core.Models;

namespace NirSync.Audio.Unix;

/// <summary>
/// Parses macOS CoreAudio device lists from `system_profiler SPAudioDataType -json`.
/// </summary>
public static class MacAudioParser
{
    public static IReadOnlyList<AudioDeviceInfo> ParseSystemProfilerJson(string json, AudioDeviceFlow flow)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];

        var list = new List<AudioDeviceInfo>();
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("SPAudioDataType", out var audioArray) ||
                audioArray.ValueKind != JsonValueKind.Array)
            {
                return [];
            }

            foreach (var group in audioArray.EnumerateArray())
            {
                if (!group.TryGetProperty("_items", out var items) || items.ValueKind != JsonValueKind.Array)
                    continue;

                foreach (var item in items.EnumerateArray())
                {
                    var name = GetString(item, "_name");
                    if (string.IsNullOrWhiteSpace(name)) continue;

                    var hasOutput = item.TryGetProperty("coreaudio_device_output", out var outEl) &&
                                    ParsePositiveInt(outEl) > 0;
                    var hasInput = item.TryGetProperty("coreaudio_device_input", out var inEl) &&
                                   ParsePositiveInt(inEl) > 0;

                    if (flow == AudioDeviceFlow.Render && !hasOutput) continue;
                    if (flow == AudioDeviceFlow.Capture && !hasInput) continue;

                    var channels = flow == AudioDeviceFlow.Render
                        ? ParsePositiveInt(outEl)
                        : ParsePositiveInt(inEl);

                    var sampleRate = 48000;
                    if (item.TryGetProperty("coreaudio_device_srate", out var srEl))
                    {
                        var parsedSr = ParsePositiveInt(srEl);
                        if (parsedSr > 0) sampleRate = parsedSr;
                    }

                    var isDefault = flow == AudioDeviceFlow.Render
                        ? IsYes(item, "coreaudio_default_audio_output_device")
                        : IsYes(item, "coreaudio_default_audio_input_device");

                    var transport = GetString(item, "coreaudio_device_transport") ?? string.Empty;
                    var isBt = transport.Contains("bluetooth", StringComparison.OrdinalIgnoreCase) ||
                               name.Contains("airpods", StringComparison.OrdinalIgnoreCase) ||
                               name.Contains("buds", StringComparison.OrdinalIgnoreCase) ||
                               name.Contains("bluetooth", StringComparison.OrdinalIgnoreCase);
                    var isVirtual = transport.Contains("virtual", StringComparison.OrdinalIgnoreCase) ||
                                    name.Contains("blackhole", StringComparison.OrdinalIgnoreCase) ||
                                    name.Contains("soundflower", StringComparison.OrdinalIgnoreCase) ||
                                    name.Contains("multi-output", StringComparison.OrdinalIgnoreCase) ||
                                    name.Contains("nirsync", StringComparison.OrdinalIgnoreCase);
                    var isHfp = isBt && ((sampleRate > 0 && sampleRate <= 16000) || channels == 1);

                    var conn = isVirtual
                        ? "Virtual"
                        : isBt
                            ? "Bluetooth"
                            : transport.Contains("usb", StringComparison.OrdinalIgnoreCase)
                                ? "USB"
                                : transport.Contains("hdmi", StringComparison.OrdinalIgnoreCase) ||
                                  transport.Contains("displayport", StringComparison.OrdinalIgnoreCase)
                                    ? "HDMI / Display"
                                    : "Wired / Built-in";

                    list.Add(new AudioDeviceInfo
                    {
                        Id = name,
                        Name = name,
                        Flow = flow,
                        SampleRate = sampleRate,
                        Channels = channels > 0 ? channels : 2,
                        IsDefault = isDefault,
                        IsBluetooth = isBt,
                        IsLikelyHandsFree = isHfp,
                        IsVirtualCable = isVirtual,
                        ConnectionType = conn
                    });
                }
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

    private static string? GetString(JsonElement el, string prop)
        => el.TryGetProperty(prop, out var val) && val.ValueKind == JsonValueKind.String
            ? val.GetString()
            : null;

    private static bool IsYes(JsonElement el, string prop)
        => string.Equals(GetString(el, prop), "spaudio_yes", StringComparison.OrdinalIgnoreCase);

    private static int ParsePositiveInt(JsonElement el)
    {
        if (el.ValueKind == JsonValueKind.Number && el.TryGetInt32(out var num)) return num;
        if (el.ValueKind == JsonValueKind.String && int.TryParse(el.GetString(), out var parsed)) return parsed;
        return 0;
    }
}
