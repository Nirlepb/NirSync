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

    public string DisplayName
    {
        get
        {
            var tags = new List<string>();
            if (IsDefault) tags.Add("Default");
            if (IsLikelyHandsFree) tags.Add("HFP - Avoid");
            else if (IsBluetooth) tags.Add("BT");
            if (IsVirtualCable) tags.Add("Virtual");
            return tags.Count == 0 ? Name : $"{Name} [{string.Join(", ", tags)}]";
        }
    }

    public override string ToString() => DisplayName;
}
