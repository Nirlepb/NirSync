namespace NirSync.Audio;

/// <summary>
/// Heuristic classifier for Bluetooth, Hands-Free (HFP), and virtual cable endpoints.
/// </summary>
public static class AudioDeviceClassifier
{
    private static readonly string[] BluetoothKeywords =
    [
        "bluetooth", "airpods", "buds", "earbuds", "headset", "wf-", "wh-", "jbl",
        "boat", "oneplus", "realme", "nothing ear", "pixel buds", "beats", "bose", "tws"
    ];

    private static readonly string[] HandsFreeKeywords =
    [
        "hands-free", "hands free", "ag audio", "hfp", "hsp"
    ];

    private static readonly string[] VirtualKeywords =
    [
        "cable input", "cable output", "vb-audio", "voicemeeter", "virtual audio", "nirsync"
    ];

    public static bool IsLikelyHandsFree(string friendlyName)
        => ContainsAny(friendlyName, HandsFreeKeywords);

    public static bool IsVirtualCable(string friendlyName)
        => ContainsAny(friendlyName, VirtualKeywords);

    public static bool IsLikelyBluetooth(string friendlyName, string? enumeratorName = null)
    {
        if (string.Equals(enumeratorName, "BTHENUM", StringComparison.OrdinalIgnoreCase) ||
            (enumeratorName?.Contains("BTH", StringComparison.OrdinalIgnoreCase) ?? false))
        {
            return true;
        }
        return ContainsAny(friendlyName, BluetoothKeywords);
    }

    private static bool ContainsAny(string source, string[] terms)
    {
        foreach (var term in terms)
        {
            if (source.Contains(term, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }
}
