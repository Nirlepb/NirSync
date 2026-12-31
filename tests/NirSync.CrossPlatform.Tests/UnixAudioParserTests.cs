using NirSync.Audio.Unix;
using NirSync.Core.Models;
using Xunit;

namespace NirSync.CrossPlatform.Tests;

public sealed class UnixAudioParserTests
{
    [Fact]
    public void LinuxPactlParser_ParsesJsonAndFlagsBluetoothHfpAndDefault()
    {
        const string json = """
        [
          {
            "name": "bluez_output.AA_BB_CC.a2dp-sink",
            "description": "OnePlus Nord Buds 2r",
            "sample_specification": "s16le 2ch 48000Hz"
          },
          {
            "name": "bluez_output.AA_BB_CC.headset-head-unit",
            "description": "OnePlus Nord Buds 2r Hands-Free",
            "sample_specification": "s16le 1ch 16000Hz"
          },
          {
            "name": "alsa_output.pci-0000_00_1f.3.analog-stereo",
            "description": "Built-in Audio Analog Stereo",
            "sample_specification": "s32le 2ch 48000Hz"
          },
          {
            "name": "NirSync_Combined",
            "description": "NirSync Combined",
            "sample_specification": "float32le 2ch 48000Hz"
          }
        ]
        """;

        var devices = LinuxPactlParser.ParseJson(json, AudioDeviceFlow.Render, "alsa_output.pci-0000_00_1f.3.analog-stereo");

        Assert.Equal(3, devices.Count); // NirSync_Combined skipped
        Assert.True(devices[0].IsDefault);
        Assert.Equal("Wired / Built-in", devices[0].ConnectionType);

        var a2dp = devices.Single(d => d.Id.Contains("a2dp-sink"));
        Assert.True(a2dp.IsBluetooth);
        Assert.False(a2dp.IsLikelyHandsFree);
        Assert.Equal(48000, a2dp.SampleRate);
        Assert.Equal(2, a2dp.Channels);

        var hfp = devices.Single(d => d.Id.Contains("headset-head-unit"));
        Assert.True(hfp.IsLikelyHandsFree);
    }

    [Fact]
    public void LinuxPactlParser_ShortListFallbackWorksAndSkipsMonitors()
    {
        const string text =
            "42\talsa_input.pci-0000.analog-stereo\tPipeWire\ts32le 2ch 48000Hz\tRUNNING\n" +
            "43\tbluez_output.11_22.a2dp-sink.monitor\tPipeWire\ts16le 2ch 48000Hz\tIDLE\n";

        var mics = LinuxPactlParser.ParseShortList(text, AudioDeviceFlow.Capture, "alsa_input.pci-0000.analog-stereo");
        Assert.Single(mics);
        Assert.True(mics[0].IsDefault);
    }

    [Fact]
    public void MacAudioParser_ParsesSystemProfilerJson()
    {
        const string json = """
        {
          "SPAudioDataType": [
            {
              "_items": [
                {
                  "_name": "MacBook Pro Speakers",
                  "coreaudio_device_output": 2,
                  "coreaudio_device_srate": 48000,
                  "coreaudio_device_transport": "coreaudio_device_type_builtin",
                  "coreaudio_default_audio_output_device": "spaudio_yes"
                },
                {
                  "_name": "AirPods Pro",
                  "coreaudio_device_output": 2,
                  "coreaudio_device_input": 1,
                  "coreaudio_device_srate": 48000,
                  "coreaudio_device_transport": "coreaudio_device_type_bluetooth"
                },
                {
                  "_name": "BlackHole 2ch",
                  "coreaudio_device_output": 2,
                  "coreaudio_device_input": 2,
                  "coreaudio_device_srate": 48000,
                  "coreaudio_device_transport": "coreaudio_device_type_virtual"
                }
              ]
            }
          ]
        }
        """;

        var outputs = MacAudioParser.ParseSystemProfilerJson(json, AudioDeviceFlow.Render);
        Assert.Equal(3, outputs.Count);
        Assert.Equal("MacBook Pro Speakers", outputs[0].Name);
        Assert.True(outputs[0].IsDefault);

        var airpods = outputs.Single(d => d.Name == "AirPods Pro");
        Assert.True(airpods.IsBluetooth);
        Assert.False(airpods.IsLikelyHandsFree);

        var bh = outputs.Single(d => d.Name == "BlackHole 2ch");
        Assert.True(bh.IsVirtualCable);
    }
}
