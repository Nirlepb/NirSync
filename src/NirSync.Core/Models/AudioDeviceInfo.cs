namespace NirSync.Core.Models;

/// <summary>
/// Direction of a Windows audio endpoint.
/// </summary>
public enum AudioDeviceFlow
{
    Render,
    Capture
}

/// <summary>
/// Describes an active Windows audio output or input device.
/// </summary>
public sealed record AudioDeviceInfo
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required AudioDeviceFlow Flow { get; init; }
    public int SampleRate { get; init; }
    public int Channels { get; init; }
    public bool IsDefault { get; init; }
    public bool IsBluetooth { get; init; }
    public bool IsLikelyHandsFree { get; init; }
    public bool IsVirtualCable { get; init; }
    public string ConnectionType { get; init; } = string.Empty;

    public string DisplayName
    {
        get
        {
            var tags = new List<string>();
            if (IsDefault) tags.Add("Default");
            if (IsLikelyHandsFree) tags.Add("HFP - Avoid");
            else if (IsBluetooth) tags.Add("BT");
            if (IsVirtualCable) tags.Add("Virtual");
            var fmt = SampleRate > 0 ? $"{SampleRate / 1000.0:0.#}kHz {Channels}ch" : string.Empty;
            var meta = new List<string>();
            if (!string.IsNullOrEmpty(fmt)) meta.Add(fmt);
            meta.AddRange(tags);
            return meta.Count == 0 ? Name : $"{Name} [{string.Join(", ", meta)}]";
        }
    }

    public override string ToString() => DisplayName;
}
