using NirSync.Core.Models;
using Xunit;

namespace NirSync.Tests;

public class SetupAdviceTests
{
    private static readonly AudioDeviceInfo Speakers = Device("Speakers (Realtek)");
    private static readonly AudioDeviceInfo Realme = Device("Headphones (realme Buds)") with { IsBluetooth = true };
    private static readonly AudioDeviceInfo AirPods = Device("Headphones (AirPods Pro)") with { IsBluetooth = true };
    private static readonly AudioDeviceInfo[] All = [Speakers, Realme, AirPods];

    private static AudioDeviceInfo Device(string name) =>
        new() { Id = name, Name = name, Flow = AudioDeviceFlow.Render, SampleRate = 48000, Channels = 2 };

    [Fact]
    public void GoodSetup_NeedsNoAdvice()
    {
        Assert.Equal(SetupAdvice.None, SetupAdvice.For(All, Speakers, Realme, AirPods, null));
    }

    [Fact]
    public void MissingEarpiece_OnlyAsksToConnectEarbuds()
    {
        var advice = SetupAdvice.For([Speakers], Speakers, Speakers, null, null);

        Assert.Equal(SetupFix.BluetoothSettings, advice.Fix);
        Assert.StartsWith("Connect both", advice.Message);
        Assert.DoesNotContain("\n", advice.Message);
    }

    [Theory]
    [InlineData(true, "Earpiece B is set to Speakers")]
    [InlineData(false, "Earpiece A is set to Speakers")]
    public void UnusedEarbuds_AreNamedWithTheSideToChange(bool speakerOnB, string expected)
    {
        var (a, b) = speakerOnB ? (Realme, Speakers) : (Speakers, Realme);

        Assert.Contains($"AirPods Pro won't play, because {expected}", SetupAdvice.For(All, null, a, b, null).Message);
    }

    [Fact]
    public void SourceThatIsAnEarpiece_NamesTheSideAndOffersSoundSettings()
    {
        var advice = SetupAdvice.For(All, AirPods, Realme, AirPods, null);

        Assert.Equal(SetupFix.SoundSettings, advice.Fix);
        Assert.Contains("can't delay Earpiece B", advice.Message);
    }

    [Fact]
    public void SeveralProblems_AreAllShown()
    {
        var advice = SetupAdvice.For(All, Realme, Realme, AirPods with { SampleRate = 44100 }, null);

        Assert.Equal(2, advice.Message.Split('\n').Length);
        Assert.Equal(SetupFix.SoundSettings, advice.Fix);
    }
}
