using NirSync.Core.Models;
using Xunit;

namespace NirSync.Tests;

public class EarpiecePickerTests
{
    private static readonly AudioDeviceInfo Speakers = Device("speakers");
    private static readonly AudioDeviceInfo Buds = Device("buds") with { IsBluetooth = true };
    private static readonly AudioDeviceInfo OtherBuds = Device("other") with { IsBluetooth = true };
    private static readonly AudioDeviceInfo CallMode = Device("call") with { IsBluetooth = true, IsLikelyHandsFree = true };

    private static AudioDeviceInfo Device(string id) => new() { Id = id, Name = id, Flow = AudioDeviceFlow.Render };

    [Fact]
    public void WantedDevices_AreUsedWhenConnected()
    {
        Assert.Equal((OtherBuds, Speakers), EarpiecePicker.Pick([Speakers, Buds, OtherBuds], "other", "speakers"));
    }

    [Fact]
    public void MissingA_DoesNotTakeTheDeviceWantedForB()
    {
        Assert.Equal((Speakers, Buds), EarpiecePicker.Pick([Buds, Speakers], "gone", "buds"));
    }

    [Fact]
    public void WithNoWishes_PrefersStereoBluetoothForA_AndAvoidsCallMode()
    {
        Assert.Equal((Buds, Speakers), EarpiecePicker.Pick([CallMode, Buds, Speakers], null, null));
    }

    [Fact]
    public void SameDeviceWantedTwice_IsOnlyUsedOnce()
    {
        Assert.Equal((Buds, Speakers), EarpiecePicker.Pick([Speakers, Buds], "buds", "buds"));
    }

    [Fact]
    public void OneOutput_LeavesBEmpty()
    {
        Assert.Equal((Speakers, null), EarpiecePicker.Pick([Speakers], null, null));
        Assert.Equal((null, null), EarpiecePicker.Pick([], "a", "b"));
    }

    [Fact]
    public void WithNoWishes_PicksBothEarbuds()
    {
        Assert.Equal((Buds, OtherBuds), EarpiecePicker.Pick([Speakers, Buds, OtherBuds], null, null));
    }

    [Theory]
    [InlineData(null, "speakers")]
    [InlineData("speakers", null)]
    public void LoneSavedSpeaker_GivesWayToTwoEarbuds(string? wantedA, string? wantedB)
    {
        Assert.Equal((Buds, OtherBuds),
            EarpiecePicker.Pick([Buds, OtherBuds, Speakers], wantedA, wantedB, speakerCanGiveWay: true));
    }

    [Fact]
    public void LoneSavedSpeaker_StaysWhenThereIsOnlyOneEarbud()
    {
        Assert.Equal((Buds, Speakers),
            EarpiecePicker.Pick([Buds, CallMode, Speakers], null, "speakers", speakerCanGiveWay: true));
    }

    [Fact]
    public void SpeakerPickedByHand_OrSavedAsPartOfAPair_Stays()
    {
        Assert.Equal((Buds, Speakers), EarpiecePicker.Pick([Buds, OtherBuds, Speakers], null, "speakers"));
        Assert.Equal((OtherBuds, Speakers),
            EarpiecePicker.Pick([Buds, OtherBuds, Speakers], "other", "speakers", speakerCanGiveWay: true));
    }

    [Fact]
    public void UnusedEarbuds_AreFoundWhenAnEarpieceIsNotBluetooth()
    {
        Assert.Equal(OtherBuds, EarpiecePicker.FindUnusedEarbuds([Speakers, Buds, OtherBuds], Buds, Speakers));
        Assert.Null(EarpiecePicker.FindUnusedEarbuds([Speakers, Buds, OtherBuds], Buds, OtherBuds));
        Assert.Null(EarpiecePicker.FindUnusedEarbuds([Speakers, Buds, CallMode], Buds, Speakers));
        Assert.Null(EarpiecePicker.FindUnusedEarbuds([Speakers], Speakers, null));
    }

    [Fact]
    public void PickSource_PrefersVirtualCableThenWiredSpeakersOverBluetoothDefault()
    {
        var btDefault = Device("bt") with { IsBluetooth = true, IsDefault = true };
        var cable = Device("cable") with { IsVirtualCable = true };

        Assert.Equal(cable, EarpiecePicker.PickSource([btDefault, Speakers, cable], null));
        Assert.Equal(Speakers, EarpiecePicker.PickSource([btDefault, Speakers], null));
        Assert.Equal(btDefault, EarpiecePicker.PickSource([btDefault, Speakers], "bt"));
        Assert.Equal(btDefault, EarpiecePicker.PickSource([btDefault], null));
        Assert.Null(EarpiecePicker.PickSource([], "missing"));
    }
}
