using NirSync.Core.Models;
using NirSync.Core.Services;
using Xunit;

namespace NirSync.Tests;

public sealed class ProfileStoreTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"NirSyncTest_{Guid.NewGuid():N}");

    [Fact]
    public void SaveLoadDeleteProfile_RoundTripsCleanly()
    {
        var store = new JsonProfileStore(_tempDir);
        var profile = new PairProfile
        {
            Id = "pair-01",
            Name = "AirPods + Buds",
            DeviceAId = "dev-a",
            DeviceAName = "AirPods",
            DeviceBId = "dev-b",
            DeviceBName = "Galaxy Buds",
            DelayAMs = 132.5,
            DelayBMs = 0,
            VolumeA = 0.85f,
            VolumeB = 1.0f
        };

        store.SaveProfile(profile);
        var loaded = store.LoadProfiles();

        Assert.Single(loaded);
        Assert.Equal("AirPods + Buds", loaded[0].Name);
        Assert.Equal(132.5, loaded[0].DelayAMs);

        Assert.True(store.DeleteProfile("pair-01"));
        Assert.Empty(store.LoadProfiles());
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }
}
