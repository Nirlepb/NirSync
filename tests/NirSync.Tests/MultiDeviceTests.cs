using NirSync.Core.Models;
using NirSync.Sync;
using Xunit;

namespace NirSync.Tests;

public sealed class MultiDeviceTests
{
    private static AudioDeviceInfo Dev(string id, bool bt = false, bool hfp = false) => new()
    {
        Id = id,
        Name = $"Device ({id})",
        Flow = AudioDeviceFlow.Render,
        IsBluetooth = bt,
        IsLikelyHandsFree = hfp,
        SampleRate = hfp ? 16000 : 48000,
        Channels = hfp ? 1 : 2
    };

    [Fact]
    public void PickMany_AssignsFourUniqueNonHfpDevices()
    {
        var list = new[]
        {
            Dev("hfp", bt: true, hfp: true),
            Dev("bt1", bt: true),
            Dev("bt2", bt: true),
            Dev("usb1"),
            Dev("spk")
        };

        var picked = EarpiecePicker.PickMany(list, [null, null, null, null], 4);

        Assert.Equal(4, picked.Count);
        Assert.All(picked, d => Assert.NotNull(d));
        Assert.All(picked, d => Assert.False(d!.IsLikelyHandsFree));
        Assert.Equal(4, picked.Select(d => d!.Id).Distinct().Count());
    }

    [Fact]
    public void PickMany_PreservesWantedSlotsAndHandlesShortage()
    {
        var list = new[] { Dev("a"), Dev("b", bt: true) };

        var picked = EarpiecePicker.PickMany(list, ["b", "missing", "a", null], 4);

        Assert.Equal("b", picked[0]?.Id);
        Assert.Equal("a", picked[2]?.Id);
        Assert.Null(picked[1]);
        Assert.Null(picked[3]);
    }

    [Fact]
    public void ComputeMultiSyncResult_AlignsFourDevicesToSlowestAndRejectsOutliers()
    {
        IReadOnlyList<DelayEstimate>[] trials =
        [
            [new(0, 100, 22, 10), new(0, 100.2, 23, 10), new(0, 420, 21, 10)], // A: 100 ms (outlier ignored)
            [new(0, 150, 22, 10), new(0, 150.4, 21, 10), new(0, 149.8, 22, 10)], // B: 150 ms
            [new(0, 210, 20, 10), new(0, 210.0, 22, 10), new(0, 210.2, 21, 10)], // C: 210 ms (slowest)
            [new(0, 130, 22, 10), new(0, 130.0, 22, 10), new(0, 129.8, 23, 10)]  // D: 130 ms
        ];

        var result = CalibrationMath.ComputeMultiSyncResult(trials, ambientNoiseDb: -50.0);

        Assert.True(result.Success);
        Assert.Equal(4, result.Measurements.Count);
        Assert.InRange(result.Measurements[0].DelayMs, 109.0, 111.0); // A delayed ~110 ms
        Assert.InRange(result.Measurements[1].DelayMs, 59.0, 61.0);   // B delayed ~60 ms
        Assert.Equal(0.0, result.Measurements[2].DelayMs);            // C slowest -> 0 ms
        Assert.InRange(result.Measurements[3].DelayMs, 79.0, 81.0);   // D delayed ~80 ms
        Assert.InRange(result.MaxSpreadMs, 109.0, 111.0);
    }

    [Fact]
    public void ComputeMultiSyncResult_FailsClearlyWhenOneDeviceHasNoValidChirp()
    {
        IReadOnlyList<DelayEstimate>[] trials =
        [
            [new(0, 100, 22, 10), new(0, 100, 22, 10)],
            [new(0, 120, 22, 10), new(0, 120, 22, 10)],
            [new(0, 10, 2.0, 0.1)] // C too quiet
        ];

        var result = CalibrationMath.ComputeMultiSyncResult(trials, ambientNoiseDb: -30.0);

        Assert.False(result.Success);
        Assert.Contains("Earpiece C", result.Message);
    }

    [Fact]
    public void PairProfile_MigratesLegacyTwoDeviceProfileAndSummarizesMulti()
    {
        var legacy = new PairProfile
        {
            Name = "Old Pair",
            DeviceAId = "id-a",
            DeviceAName = "Buds A",
            DeviceBId = "id-b",
            DeviceBName = "Buds B",
            DelayAMs = 12.5,
            DelayBMs = 0
        };

        var slots = legacy.GetEffectiveSlots();
        Assert.Equal(2, slots.Count);
        Assert.Equal("id-a", slots[0].DeviceId);
        Assert.Equal(12.5, slots[0].DelayMs);
        Assert.Equal("+12.5 ms", legacy.Summary);

        var group = new PairProfile
        {
            Name = "Study Group",
            Slots =
            [
                new() { Label = "A", DeviceId = "a", DelayMs = 45 },
                new() { Label = "B", DeviceId = "b", DelayMs = 15 },
                new() { Label = "C", DeviceId = "c", DelayMs = 0 }
            ]
        };

        Assert.Equal("3 devices • max 45 ms", group.Summary);
    }
}
