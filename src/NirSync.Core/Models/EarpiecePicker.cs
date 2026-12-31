namespace NirSync.Core.Models;

/// <summary>Chooses which connected outputs to show as earpieces A and B, and source defaults.</summary>
public static class EarpiecePicker
{
    /// <summary>
    /// Honours the wanted devices that are connected, then fills any gap with the best
    /// remaining output. A and B are never the same device.
    /// </summary>
    public static (AudioDeviceInfo? A, AudioDeviceInfo? B) Pick(
        IReadOnlyList<AudioDeviceInfo> outputs, string? wantedA, string? wantedB)
    {
        var a = outputs.FirstOrDefault(d => d.Id == wantedA);
        var b = outputs.FirstOrDefault(d => d.Id == wantedB && d.Id != a?.Id);

        a ??= outputs.FirstOrDefault(d => d.Id != b?.Id && d.IsBluetooth && !d.IsLikelyHandsFree)
            ?? outputs.FirstOrDefault(d => d.Id != b?.Id && !d.IsLikelyHandsFree)
            ?? outputs.FirstOrDefault(d => d.Id != b?.Id);
        b ??= outputs.FirstOrDefault(d => d.Id != a?.Id && !d.IsLikelyHandsFree)
            ?? outputs.FirstOrDefault(d => d.Id != a?.Id);
        return (a, b);
    }

    /// <summary>
    /// Picks <paramref name="count"/> unique outputs (2..4). Honours wanted IDs that are connected,
    /// then fills remaining slots with stereo Bluetooth outputs first, then other non-HFP outputs.
    /// </summary>
    public static IReadOnlyList<AudioDeviceInfo?> PickMany(
        IReadOnlyList<AudioDeviceInfo> outputs,
        IReadOnlyList<string?> wantedIds,
        int count)
    {
        var clamped = Math.Clamp(count, 2, 4);
        var chosen = new AudioDeviceInfo?[clamped];
        var usedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Pass 1: preserve any wanted device that is still connected and unique
        for (var i = 0; i < clamped; i++)
        {
            var wanted = i < wantedIds.Count ? wantedIds[i] : null;
            if (string.IsNullOrEmpty(wanted)) continue;
            var match = outputs.FirstOrDefault(d => d.Id == wanted && !usedIds.Contains(d.Id));
            if (match is not null)
            {
                chosen[i] = match;
                usedIds.Add(match.Id);
            }
        }

        // Pass 2: fill empty slots (slot 0 prefers stereo BT first, others prefer non-HFP)
        for (var i = 0; i < clamped; i++)
        {
            if (chosen[i] is not null) continue;
            var pick = (i == 0
                    ? outputs.FirstOrDefault(d => !usedIds.Contains(d.Id) && d.IsBluetooth && !d.IsLikelyHandsFree)
                    : null)
                ?? outputs.FirstOrDefault(d => !usedIds.Contains(d.Id) && d.IsBluetooth && !d.IsLikelyHandsFree)
                ?? outputs.FirstOrDefault(d => !usedIds.Contains(d.Id) && !d.IsLikelyHandsFree)
                ?? outputs.FirstOrDefault(d => !usedIds.Contains(d.Id));
            if (pick is not null)
            {
                chosen[i] = pick;
                usedIds.Add(pick.Id);
            }
        }

        return chosen;
    }

    /// <summary>
    /// Chooses the audio source to capture from: honours a saved device if still connected,
    /// then prefers a default virtual cable, then Windows' active default output (so sound plays
    /// right away with zero flat meters for first-time users), then any virtual cable or speaker.
    /// </summary>
    public static AudioDeviceInfo? PickSource(
        IReadOnlyList<AudioDeviceInfo> outputs, string? wantedSource)
    {
        return outputs.FirstOrDefault(d => d.Id == wantedSource)
            ?? outputs.FirstOrDefault(d => d.IsVirtualCable && d.IsDefault)
            ?? outputs.FirstOrDefault(d => d.IsDefault)
            ?? outputs.FirstOrDefault(d => d.IsVirtualCable)
            ?? outputs.FirstOrDefault(d => !d.IsBluetooth && !d.IsLikelyHandsFree)
            ?? outputs.FirstOrDefault();
    }

    /// <summary>
    /// Finds the matching stereo (non-HFP) endpoint for a call-mode Bluetooth earpiece, if available.
    /// </summary>
    public static AudioDeviceInfo? FindStereoMatch(
        IReadOnlyList<AudioDeviceInfo> outputs, AudioDeviceInfo hfpDevice)
    {
        if (!hfpDevice.IsLikelyHandsFree) return null;

        var targetTitle = DeviceLabel.Title(hfpDevice);
        return outputs.FirstOrDefault(d =>
            !d.IsLikelyHandsFree &&
            d.Id != hfpDevice.Id &&
            string.Equals(DeviceLabel.Title(d), targetTitle, StringComparison.OrdinalIgnoreCase));
    }
}
