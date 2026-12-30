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
    public void PickSource_PrefersSavedThenDefaultVirtualCableThenWindowsDefault()
    {
        var btDefault = Device("bt") with { IsBluetooth = true, IsDefault = true };
        var cable = Device("cable") with { IsVirtualCable = true };
        var cableDefault = cable with { IsDefault = true };

        Assert.Equal(cableDefault, EarpiecePicker.PickSource([btDefault, Speakers, cableDefault], null));
        Assert.Equal(btDefault, EarpiecePicker.PickSource([btDefault, Speakers, cable], null));
        Assert.Equal(Speakers, EarpiecePicker.PickSource([Buds, Speakers], "speakers"));
        Assert.Equal(cable, EarpiecePicker.PickSource([Buds, cable], null));
        Assert.Null(EarpiecePicker.PickSource([], "missing"));
    }

    [Fact]
    public void FindStereoMatch_FindsStereoTwinForHandsFreeDevice()
    {
        var hfp = Device("hfp") with { Name = "Headphones (Soundcore Q30)", IsBluetooth = true, IsLikelyHandsFree = true, SampleRate = 16000, Channels = 1 };
        var stereo = Device("stereo") with { Name = "Headphones (Soundcore Q30)", IsBluetooth = true, SampleRate = 48000, Channels = 2 };

        Assert.Equal(stereo, EarpiecePicker.FindStereoMatch([hfp, Speakers, stereo], hfp));
        Assert.Null(EarpiecePicker.FindStereoMatch([hfp, Speakers], hfp));
        Assert.Null(EarpiecePicker.FindStereoMatch([hfp, stereo], stereo));
    }
}
