namespace NirSync.Audio;

/// <summary>
/// Universal classifier for Bluetooth, Hands-Free (HFP), USB, wired, HDMI, and virtual audio endpoints.
/// Prefers Windows PnP enumerator names so every brand of hardware works accurately.
/// </summary>
public static class AudioDeviceClassifier
{
    private static readonly string[] BluetoothKeywords =
    [
        "bluetooth", "airpods", "buds", "earbuds", "earphones", "headset", "wireless",
        "wf-", "wh-", "jbl", "boat", "oneplus", "realme", "nothing ear", "cmf",
        "pixel buds", "beats", "bose", "tws", "sony", "samsung", "galaxy",
        "sennheiser", "marshall", "skullcandy", "soundcore", "anker", "edifier",
        "qcy", "mivi", "noise", "boult", "ptron", "crossbeats", "oppo", "vivo",
        "xiaomi", "redmi", "huawei", "honor", "audio-technica", "beyerdynamic",
        "leaf", "zebronics", "zeb-", "truke", "wing", "hammer", "poco", "jabra",
        "plantronics", "poly", "shure", "akg", "bang & olufsen", "b&o", "bowers",
        "technics", "tozo", "earfun", "baseus", "ugreen", "haylou", "soundpeats",
        "fiio", "moondrop", "nothing", "razer", "hyperx", "steelseries", "corsair"
    ];

    private static readonly string[] HandsFreeKeywords =
    [
        "hands-free", "hands free", "ag audio", "hfp", "hsp", "telephony"
    ];

    private static readonly string[] VirtualKeywords =
    [
        "cable input", "cable output", "vb-audio", "voicemeeter", "virtual audio",
        "nirsync", "blackhole", "hi-fi cable", "vac "
    ];

    private static readonly string[] HdmiKeywords =
    [
        "hdmi", "displayport", "nvidia high definition", "amd high definition",
        "intel(r) display audio", "intel display audio"
    ];

    public static bool IsLikelyHandsFree(string friendlyName, string? enumeratorName = null)
    {
        if (string.Equals(enumeratorName, "BTHHFENUM", StringComparison.OrdinalIgnoreCase))
            return true;
        return ContainsAny(friendlyName, HandsFreeKeywords);
    }

    public static bool IsVirtualCable(string friendlyName)
        => ContainsAny(friendlyName, VirtualKeywords);

    public static bool IsLikelyBluetooth(string friendlyName, string? enumeratorName = null)
    {
        if (!string.IsNullOrWhiteSpace(enumeratorName))
        {
            if (enumeratorName.Contains("BTH", StringComparison.OrdinalIgnoreCase))
                return true;
            // Authoritative non-Bluetooth buses (note: Intel SST Bluetooth offload can report INTELAUDIO,
            // so we still allow brand/Bluetooth matching on INTELAUDIO endpoints).
            if (enumeratorName.Equals("HDAUDIO", StringComparison.OrdinalIgnoreCase) ||
                enumeratorName.Equals("USB", StringComparison.OrdinalIgnoreCase) ||
                enumeratorName.Equals("ROOT", StringComparison.OrdinalIgnoreCase))
            {
                return friendlyName.Contains("bluetooth", StringComparison.OrdinalIgnoreCase)
                    || friendlyName.Contains("bt ", StringComparison.OrdinalIgnoreCase);
            }
        }
        return ContainsAny(friendlyName, BluetoothKeywords);
    }

    public static string ClassifyConnection(
        string friendlyName,
        string? enumeratorName,
        bool isBluetooth,
        bool isVirtualCable)
    {
        if (isVirtualCable) return "Virtual";
        if (isBluetooth) return "Bluetooth";
        if (string.Equals(enumeratorName, "USB", StringComparison.OrdinalIgnoreCase) ||
            friendlyName.Contains("usb", StringComparison.OrdinalIgnoreCase))
            return "USB";
        if (ContainsAny(friendlyName, HdmiKeywords)) return "HDMI / Display";
        if (string.Equals(enumeratorName, "HDAUDIO", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(enumeratorName, "INTELAUDIO", StringComparison.OrdinalIgnoreCase))
            return "Wired / Built-in";
        return string.Empty;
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
