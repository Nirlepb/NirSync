using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using NirSync.Audio;
using NirSync.Core.Models;

Console.Title = "NirSync Hardware Probe";
Console.WriteLine("=========================================");
Console.WriteLine("  NirSync v0.1 — Dual-Output Probe CLI");
Console.WriteLine("=========================================");
Console.WriteLine();

using var deviceService = new DeviceService();
var renders = deviceService.GetRenderDevices();
var captures = deviceService.GetCaptureDevices();

Console.WriteLine("ACTIVE OUTPUT (RENDER) DEVICES:");
for (var i = 0; i < renders.Count; i++)
{
    var d = renders[i];
    Console.WriteLine($"  [{i}] {d.DisplayName}  ({d.SampleRate} Hz, {d.Channels}ch)");
}

Console.WriteLine();
Console.WriteLine("ACTIVE INPUT (CAPTURE) DEVICES:");
for (var i = 0; i < captures.Count; i++)
{
    var d = captures[i];
    Console.WriteLine($"  [{i}] {d.DisplayName}  ({d.SampleRate} Hz, {d.Channels}ch)");
}

if (args.Contains("--list", StringComparer.OrdinalIgnoreCase))
{
    Console.WriteLine();
    Console.WriteLine("Run without --list to play a simultaneous dual-output chime test.");
    return 0;
}

if (renders.Count < 2)
{
    Console.WriteLine();
    Console.ForegroundColor = ConsoleColor.Yellow;
    Console.WriteLine("Need at least 2 active output devices to test simultaneous playback.");
    Console.WriteLine("Connect two Bluetooth earpieces (or 1 Bluetooth + 1 wired/USB) and re-run.");
    Console.ResetColor();
    return 1;
}

Console.WriteLine();
var idxA = PromptIndex("Pick Earpiece A index", renders.Count);
var idxB = PromptIndex("Pick Earpiece B index", renders.Count);
if (idxA == idxB)
{
    Console.WriteLine("Please pick two different devices.");
    return 1;
}

Console.Write("Extra delay on Device A in ms (default 0): ");
double.TryParse(Console.ReadLine(), out var delayAMs);
Console.Write("Extra delay on Device B in ms (default 0): ");
double.TryParse(Console.ReadLine(), out var delayBMs);

var devInfoA = renders[idxA];
var devInfoB = renders[idxB];

Console.WriteLine();
Console.WriteLine($"Testing simultaneous playback:");
Console.WriteLine($"  A: {devInfoA.Name}  (440 Hz tone, +{delayAMs:F0} ms)");
Console.WriteLine($"  B: {devInfoB.Name}  (554 Hz tone, +{delayBMs:F0} ms)");
Console.WriteLine();

using var enumerator = new MMDeviceEnumerator();
try
{
    using var mmA = enumerator.GetDevice(devInfoA.Id);
    using var mmB = enumerator.GetDevice(devInfoB.Id);

    var toneA = CreateChime(440.0, 2.0, 0.25);
    var toneB = CreateChime(554.37, 2.0, 0.25);

    using var outA = new WasapiOut(mmA, AudioClientShareMode.Shared, useEventSync: true, latency: 50);
    using var outB = new WasapiOut(mmB, AudioClientShareMode.Shared, useEventSync: true, latency: 50);

    outA.Init(toneA);
    outB.Init(toneB);

    var taskA = Task.Run(async () =>
    {
        if (delayAMs > 0) await Task.Delay(TimeSpan.FromMilliseconds(delayAMs));
        outA.Play();
        await Task.Delay(2200);
    });

    var taskB = Task.Run(async () =>
    {
        if (delayBMs > 0) await Task.Delay(TimeSpan.FromMilliseconds(delayBMs));
        outB.Play();
        await Task.Delay(2200);
    });

    await Task.WhenAll(taskA, taskB);

    Console.ForegroundColor = ConsoleColor.Green;
    Console.WriteLine("PASS: Windows opened and played both outputs simultaneously without error!");
    Console.ResetColor();
    Console.WriteLine("Did you hear a smooth major-third chord in BOTH earpieces?");
}
catch (Exception ex)
{
    Console.ForegroundColor = ConsoleColor.Red;
    Console.WriteLine($"FAIL: {ex.Message}");
    Console.ResetColor();
    return 2;
}

return 0;

static int PromptIndex(string prompt, int max)
{
    while (true)
    {
        Console.Write($"{prompt} (0-{max - 1}): ");
        if (int.TryParse(Console.ReadLine(), out var idx) && idx >= 0 && idx < max)
            return idx;
        Console.WriteLine("Invalid index, try again.");
    }
}

static ISampleProvider CreateChime(double freqHz, double seconds, double gain)
{
    var sig = new SignalGenerator(48000, 2)
    {
        Type = SignalGeneratorType.Sin,
        Frequency = freqHz,
        Gain = gain
    };
    return sig.Take(TimeSpan.FromSeconds(seconds));
}
