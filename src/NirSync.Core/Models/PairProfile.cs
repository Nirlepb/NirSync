namespace NirSync.Core.Models;

/// <summary>
/// Saved configuration for a specific pair of listening devices.
/// </summary>
public sealed class PairProfile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = "My Pair";
    public string DeviceAId { get; set; } = string.Empty;
    public string DeviceAName { get; set; } = string.Empty;
    public string DeviceBId { get; set; } = string.Empty;
    public string DeviceBName { get; set; } = string.Empty;
    public double DelayAMs { get; set; }
    public double DelayBMs { get; set; }
    public float VolumeA { get; set; } = 1.0f;
    public float VolumeB { get; set; } = 1.0f;
    public bool MutedA { get; set; }
    public bool MutedB { get; set; }
    public DateTime LastSyncedUtc { get; set; } = DateTime.UtcNow;

    /// <summary>
    /// Signed delay offset in milliseconds (positive delays A, negative delays B).
    /// </summary>
    public double RelativeOffsetMs => DelayAMs - DelayBMs;
}
