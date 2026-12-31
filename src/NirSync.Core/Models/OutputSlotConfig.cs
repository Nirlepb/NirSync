namespace NirSync.Core.Models;

/// <summary>
/// Saved configuration for a single listener output slot (A, B, C, or D).
/// </summary>
public sealed class OutputSlotConfig
{
    public string Label { get; set; } = "A";
    public string DeviceId { get; set; } = string.Empty;
    public string DeviceName { get; set; } = string.Empty;
    public double DelayMs { get; set; }
    public float Volume { get; set; } = 1.0f;
    public bool Muted { get; set; }
    public float Balance { get; set; }
}

/// <summary>
/// Real-time telemetry for a single active output branch.
/// </summary>
public readonly record struct AudioSlotTelemetry(
    float Peak,
    float Rms,
    double BufferFillPercent,
    long Dropouts,
    string Backend = "WASAPI");
