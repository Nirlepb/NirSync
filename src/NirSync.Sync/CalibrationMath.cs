using NirSync.Core.Models;

namespace NirSync.Sync;

/// <summary>
/// Aggregates repeated chirp measurements with SNR gating and MAD outlier rejection.
/// </summary>
public static class CalibrationMath
{
    public static (double MedianMs, double MedianSnrDb, int ValidCount) AggregateTrials(
        IEnumerable<DelayEstimate> trials,
        double minSnrDb = DelayEstimator.DefaultMinSnrDb,
        double maxMadMs = 8.0)
    {
        var good = trials.Where(t => t.SnrDb >= minSnrDb).ToList();
        if (good.Count == 0)
            return (0, 0, 0);

        var medianMs = Median(good.Select(g => g.DelayMs).ToList());
        var absDevs = good.Select(g => Math.Abs(g.DelayMs - medianMs)).ToList();
        var mad = Median(absDevs);

        // Keep points consistent with the median (handles rare cough/door-slam spikes)
        var threshold = Math.Max(maxMadMs, 3.0 * 1.4826 * mad);
        var inliers = good.Count >= 3
            ? good.Where(g => Math.Abs(g.DelayMs - medianMs) <= threshold).ToList()
            : good;

        if (inliers.Count == 0)
            inliers = good;

        return (
            MedianMs: Median(inliers.Select(i => i.DelayMs).ToList()),
            MedianSnrDb: Median(inliers.Select(i => i.SnrDb).ToList()),
            ValidCount: inliers.Count);
    }

    /// <summary>
    /// Computes per-earpiece compensation delays from both sets of chirp trials.
    /// Mic input latency cancels out completely because both earpieces share the same mic path.
    /// </summary>
    public static SyncResult ComputeSyncResult(
        IReadOnlyList<DelayEstimate> trialsA,
        IReadOnlyList<DelayEstimate> trialsB,
        double ambientNoiseDb,
        double minSnrDb = DelayEstimator.DefaultMinSnrDb)
    {
        var (arrivalA, snrA, validA) = AggregateTrials(trialsA, minSnrDb);
        var (arrivalB, snrB, validB) = AggregateTrials(trialsB, minSnrDb);

        if (validA == 0 && validB == 0)
            return SyncResult.Failed("Could not detect chirp on either earpiece. Hold each earpiece closer to the laptop mic and turn volume up.", ambientNoiseDb);
        if (validA == 0)
            return SyncResult.Failed("Could not detect chirp on Earpiece A. Hold it closer to the laptop mic and retry.", ambientNoiseDb);
        if (validB == 0)
            return SyncResult.Failed("Could not detect chirp on Earpiece B. Hold it closer to the laptop mic and retry.", ambientNoiseDb);

        // Delay the faster earpiece so both reach ears together
        var diff = arrivalB - arrivalA;
        var delayA = diff > 0 ? diff : 0.0;
        var delayB = diff < 0 ? -diff : 0.0;

        var message = Math.Abs(diff) < 1.5
            ? $"Already in sync (within {Math.Abs(diff):F1} ms)."
            : $"Synced! Delay {(diff > 0 ? "Earpiece A" : "Earpiece B")} by {Math.Abs(diff):F1} ms.";

        return new SyncResult
        {
            Success = true,
            ArrivalAMs = Math.Round(arrivalA, 2),
            ArrivalBMs = Math.Round(arrivalB, 2),
            DelayAMs = Math.Round(delayA, 2),
            DelayBMs = Math.Round(delayB, 2),
            SnrADb = Math.Round(snrA, 1),
            SnrBDb = Math.Round(snrB, 1),
            AmbientNoiseDb = Math.Round(ambientNoiseDb, 1),
            ValidTrialsA = validA,
            ValidTrialsB = validB,
            Message = message
        };
    }

    public static double Median(IList<double> values)
    {
        if (values.Count == 0) return 0;
        var sorted = values.OrderBy(v => v).ToList();
        var mid = sorted.Count / 2;
        return sorted.Count % 2 == 1
            ? sorted[mid]
            : 0.5 * (sorted[mid - 1] + sorted[mid]);
    }

    /// <summary>
    /// Computes compensation delays across 2 to 4 earpieces.
    /// The slowest device plays at 0 ms; every faster device is delayed to match it.
    /// </summary>
    public static MultiSyncResult ComputeMultiSyncResult(
        IReadOnlyList<IReadOnlyList<DelayEstimate>> perDeviceTrials,
        double ambientNoiseDb,
        double minSnrDb = DelayEstimator.DefaultMinSnrDb)
    {
        if (perDeviceTrials.Count < 2)
            return MultiSyncResult.Failed("At least 2 devices are required to calibrate.", ambientNoiseDb);

        string[] labels = ["A", "B", "C", "D"];
        var arrivals = new List<(string Label, double ArrivalMs, double SnrDb, int Valid)>();
        var missing = new List<string>();

        for (var i = 0; i < perDeviceTrials.Count; i++)
        {
            var label = i < labels.Length ? labels[i] : $"{i + 1}";
            var (medianMs, snrDb, valid) = AggregateTrials(perDeviceTrials[i], minSnrDb);
            if (valid == 0)
            {
                missing.Add($"Earpiece {label}");
            }
            else
            {
                arrivals.Add((label, medianMs, snrDb, valid));
            }
        }

        if (missing.Count > 0)
        {
            return MultiSyncResult.Failed(
                $"Could not detect chirp on {string.Join(", ", missing)}. Hold each closer to the laptop mic and retry.",
                ambientNoiseDb);
        }

        var slowest = arrivals.Max(a => a.ArrivalMs);
        var measurements = arrivals
            .Select(a => new DeviceSyncMeasurement(
                Label: a.Label,
                ArrivalMs: Math.Round(a.ArrivalMs, 2),
                DelayMs: Math.Round(Math.Max(0.0, slowest - a.ArrivalMs), 2),
                SnrDb: Math.Round(a.SnrDb, 1),
                ValidTrials: a.Valid))
            .ToList();

        var spread = measurements.Max(m => m.ArrivalMs) - measurements.Min(m => m.ArrivalMs);
        var msg = spread < 1.5
            ? $"All {measurements.Count} earpieces are already in sync (within {spread:F1} ms)."
            : $"Synced {measurements.Count} earpieces! Spread before sync: {spread:F1} ms.";

        return new MultiSyncResult
        {
            Success = true,
            Measurements = measurements,
            AmbientNoiseDb = Math.Round(ambientNoiseDb, 1),
            Message = msg
        };
    }
}
