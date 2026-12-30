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
