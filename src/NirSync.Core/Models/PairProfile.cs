namespace NirSync.Core.Models;

/// <summary>
/// Saved configuration for a group of 2 to 4 listening devices.
/// Legacy A/B properties remain so profiles saved by older versions load cleanly.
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
    public List<OutputSlotConfig> Slots { get; set; } = [];
    public DateTime LastSyncedUtc { get; set; } = DateTime.UtcNow;

    /// <summary>
    /// Signed delay offset in milliseconds (positive delays A, negative delays B).
    /// </summary>
    public double RelativeOffsetMs => DelayAMs - DelayBMs;

    /// <summary>
    /// Returns the active output slots (2..4), falling back to legacy A/B fields when needed.
    /// </summary>
    public IReadOnlyList<OutputSlotConfig> GetEffectiveSlots()
    {
        if (Slots.Count >= 2)
            return Slots;

        return
        [
            new OutputSlotConfig
            {
                Label = "A",
                DeviceId = DeviceAId,
                DeviceName = DeviceAName,
                DelayMs = DelayAMs,
                Volume = VolumeA,
                Muted = MutedA
            },
            new OutputSlotConfig
            {
                Label = "B",
                DeviceId = DeviceBId,
                DeviceName = DeviceBName,
                DelayMs = DelayBMs,
                Volume = VolumeB,
                Muted = MutedB
            }
        ];
    }

    public string Summary
    {
        get
        {
            var effective = GetEffectiveSlots();
            if (effective.Count <= 2)
                return $"{RelativeOffsetMs:+0.0;−0.0;0.0} ms";

            var maxDelay = effective.Max(s => s.DelayMs);
            return $"{effective.Count} devices • max {maxDelay:F0} ms";
        }
    }
}
