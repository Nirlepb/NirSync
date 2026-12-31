namespace NirSync.Core.Models;

/// <summary>
/// Output of a single auto-sync calibration measurement across both earpieces.
/// </summary>
public sealed record SyncResult
{
    public required bool Success { get; init; }
    public required double ArrivalAMs { get; init; }
    public required double ArrivalBMs { get; init; }
    public required double DelayAMs { get; init; }
    public required double DelayBMs { get; init; }
    public required double SnrADb { get; init; }
    public required double SnrBDb { get; init; }
    public required double AmbientNoiseDb { get; init; }
    public required int ValidTrialsA { get; init; }
    public required int ValidTrialsB { get; init; }
    public required string Message { get; init; }
    public DateTime TimestampUtc { get; init; } = DateTime.UtcNow;

    /// <summary>
    /// Absolute timing difference measured before applying delay correction.
    /// </summary>
    public double MeasuredSkewMs => Math.Abs(ArrivalAMs - ArrivalBMs);

    public string FasterDevice => ArrivalAMs <= ArrivalBMs ? "Earpiece A" : "Earpiece B";

    public static SyncResult Failed(string message, double ambientNoiseDb = -90) => new()
    {
        Success = false,
        ArrivalAMs = 0,
        ArrivalBMs = 0,
        DelayAMs = 0,
        DelayBMs = 0,
        SnrADb = 0,
        SnrBDb = 0,
        AmbientNoiseDb = ambientNoiseDb,
        ValidTrialsA = 0,
        ValidTrialsB = 0,
        Message = message
    };
}

/// <summary>
/// Per-device measurement inside a multi-device (2–4 output) calibration run.
/// </summary>
public sealed record DeviceSyncMeasurement(
    string Label,
    double ArrivalMs,
    double DelayMs,
    double SnrDb,
    int ValidTrials);

/// <summary>
/// Output of a multi-device auto-sync calibration (2–4 earpieces).
/// The slowest device plays at 0 ms; every faster device is delayed to match it.
/// </summary>
public sealed record MultiSyncResult
{
    public required bool Success { get; init; }
    public required IReadOnlyList<DeviceSyncMeasurement> Measurements { get; init; }
    public required double AmbientNoiseDb { get; init; }
    public required string Message { get; init; }
    public DateTime TimestampUtc { get; init; } = DateTime.UtcNow;

    public double MaxSpreadMs => Measurements.Count < 2
        ? 0
        : Measurements.Max(m => m.ArrivalMs) - Measurements.Min(m => m.ArrivalMs);

    public static MultiSyncResult Failed(string message, double ambientNoiseDb = -90) => new()
    {
        Success = false,
        Measurements = [],
        AmbientNoiseDb = ambientNoiseDb,
        Message = message
    };
}
