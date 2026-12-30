using NirSync.Audio;
using Xunit;

namespace NirSync.Tests;

public sealed class AudioDeviceClassifierTests
{
    [Theory]
    [InlineData("Headphones (Sony WH-1000XM5)", "BTHENUM")]
    [InlineData("Headphones (Generic Earphone)", "BTHENUM")]
    [InlineData("Headphones (Custom Brand Z9)", "BTHLE")]
    [InlineData("Headphones (Soundcore Liberty 4)", "INTELAUDIO")]
    [InlineData("Headphones (Sennheiser Momentum 4)", null)]
    [InlineData("Headphones (Skullcandy Crusher)", null)]
    [InlineData("Headphones (Mivi DuoPods)", null)]
    [InlineData("Headphones (Marshall Major IV)", null)]
    public void IsLikelyBluetooth_RecognizesAnyBrandAndEnumerator(string name, string? enumerator)
    {
        Assert.True(AudioDeviceClassifier.IsLikelyBluetooth(name, enumerator));
    }

    [Theory]
    [InlineData("Speakers (Realtek(R) Audio)", "HDAUDIO")]
    [InlineData("Speakers (AB13X USB Audio)", "USB")]
    [InlineData("CABLE Input (VB-Audio Virtual Cable)", "ROOT")]
    public void IsLikelyBluetooth_DoesNotFlagWiredOrVirtual(string name, string? enumerator)
    {
        Assert.False(AudioDeviceClassifier.IsLikelyBluetooth(name, enumerator));
    }

    [Theory]
    [InlineData("Headset (AirPods Hands-Free)", null)]
    [InlineData("Headphones (Custom Earbuds)", "BTHHFENUM")]
    [InlineData("Headset (JBL AG Audio)", null)]
    public void IsLikelyHandsFree_DetectsCallModeEndpoints(string name, string? enumerator)
    {
        Assert.True(AudioDeviceClassifier.IsLikelyHandsFree(name, enumerator));
    }

    [Fact]
    public void ClassifyConnection_ReturnsReadableLabel()
    {
        Assert.Equal("Virtual", AudioDeviceClassifier.ClassifyConnection("CABLE Input (VB-Audio Virtual Cable)", "ROOT", false, true));
        Assert.Equal("Bluetooth", AudioDeviceClassifier.ClassifyConnection("Headphones (Any)", "BTHENUM", true, false));
        Assert.Equal("USB", AudioDeviceClassifier.ClassifyConnection("Speakers (AB13X USB Audio)", "USB", false, false));
        Assert.Equal("HDMI / Display", AudioDeviceClassifier.ClassifyConnection("DELL Monitor (NVIDIA High Definition Audio)", "HDAUDIO", false, false));
        Assert.Equal("Wired / Built-in", AudioDeviceClassifier.ClassifyConnection("Speakers (Realtek(R) Audio)", "HDAUDIO", false, false));
    }
}
