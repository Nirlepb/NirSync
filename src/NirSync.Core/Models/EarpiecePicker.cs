namespace NirSync.Core.Models;

/// <summary>Chooses which connected outputs to show as earpieces A and B.</summary>
public static class EarpiecePicker
{
    /// <summary>
    /// Honours the wanted devices that are connected, then fills any gap with the best
    /// remaining output, earbuds first. A and B are never the same device.
    /// </summary>
    /// <param name="speakerCanGiveWay">
    /// Lets two connected earbuds replace a speaker that was saved without a partner. Someone
    /// who set only one side before their earbuds were connected would otherwise hear just one.
    /// </param>
    public static (AudioDeviceInfo? A, AudioDeviceInfo? B) Pick(
        IReadOnlyList<AudioDeviceInfo> outputs, string? wantedA, string? wantedB, bool speakerCanGiveWay = false)
    {
        var a = outputs.FirstOrDefault(d => d.Id == wantedA);
        var b = outputs.FirstOrDefault(d => d.Id == wantedB && d.Id != a?.Id);

        if (speakerCanGiveWay && outputs.Count(IsEarbuds) >= 2)
        {
            if (wantedB is null && a is { IsBluetooth: false }) a = null;
            if (wantedA is null && b is { IsBluetooth: false }) b = null;
        }

        a ??= BestExcept(outputs, b);
        b ??= BestExcept(outputs, a);
        return (a, b);
    }

    /// <summary>Connected earbuds nobody is hearing, when an earpiece is set to something else.</summary>
    public static AudioDeviceInfo? FindUnusedEarbuds(
        IReadOnlyList<AudioDeviceInfo> outputs, AudioDeviceInfo? a, AudioDeviceInfo? b)
    {
        if (a is not { IsBluetooth: false } && b is not { IsBluetooth: false }) return null;
        return outputs.FirstOrDefault(d => IsEarbuds(d) && d.Id != a?.Id && d.Id != b?.Id);
    }

    private static AudioDeviceInfo? BestExcept(IReadOnlyList<AudioDeviceInfo> outputs, AudioDeviceInfo? taken)
    {
        var free = outputs.Where(d => d.Id != taken?.Id).ToList();
        return free.FirstOrDefault(IsEarbuds)
            ?? free.FirstOrDefault(d => !d.IsLikelyHandsFree)
            ?? free.FirstOrDefault();
    }

    private static bool IsEarbuds(AudioDeviceInfo device) => device.IsBluetooth && !device.IsLikelyHandsFree;

    /// <summary>
    /// Chooses the audio source to capture from: honours a saved device if still connected,
    /// then prefers a virtual cable, then a wired/built-in speaker (avoiding Bluetooth earbuds
    /// so both earpieces can receive delayed audio), then Windows default.
    /// </summary>
    public static AudioDeviceInfo? PickSource(
        IReadOnlyList<AudioDeviceInfo> outputs, string? wantedSource)
    {
        return outputs.FirstOrDefault(d => d.Id == wantedSource)
            ?? outputs.FirstOrDefault(d => d.IsVirtualCable)
            ?? outputs.FirstOrDefault(d => !d.IsBluetooth && !d.IsLikelyHandsFree && d.IsDefault)
            ?? outputs.FirstOrDefault(d => !d.IsBluetooth && !d.IsLikelyHandsFree)
            ?? outputs.FirstOrDefault(d => d.IsDefault)
            ?? outputs.FirstOrDefault();
    }
}
