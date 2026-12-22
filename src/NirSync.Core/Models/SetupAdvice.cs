namespace NirSync.Core.Models;

/// <summary>The Windows settings page that solves a setup problem.</summary>
public enum SetupFix
{
    None,
    BluetoothSettings,
    SoundSettings
}

/// <summary>What to tell someone about the devices they have chosen.</summary>
public sealed record SetupAdvice(string Message, SetupFix Fix)
{
    public static readonly SetupAdvice None = new(string.Empty, SetupFix.None);

    public static SetupAdvice For(
        IReadOnlyList<AudioDeviceInfo> outputs,
        AudioDeviceInfo? source, AudioDeviceInfo? a, AudioDeviceInfo? b, AudioDeviceInfo? mic)
    {
        // Nothing else matters until there are two devices to play on
        if (a is null || b is null)
            return new("Connect both pairs of earbuds in Bluetooth settings. They appear here by themselves.", SetupFix.BluetoothSettings);

        var problems = new List<SetupAdvice>();
        if (EarpiecePicker.FindUnusedEarbuds(outputs, a, b) is { } unused)
        {
            var (side, other) = b.IsBluetooth ? ("A", a) : ("B", b);
            var name = DeviceLabel.Title(unused);
            problems.Add(new($"{name} won't play, because Earpiece {side} is set to {DeviceLabel.Title(other)}. To hear both, choose {name} as Earpiece {side}.", SetupFix.None));
        }
        if (a.IsLikelyHandsFree || b.IsLikelyHandsFree)
            problems.Add(new("An earpiece is in call mode, which sounds poor. Pick its stereo entry instead.", SetupFix.None));
        if (a.SampleRate != b.SampleRate)
            problems.Add(new($"Sample rates differ ({a.SampleRate} vs {b.SampleRate} Hz), so NirSync is converting one of them.", SetupFix.None));
        if (mic is not null && (mic.IsBluetooth || mic.IsLikelyHandsFree))
            problems.Add(new("The Auto-Sync microphone looks like Bluetooth. Pick your laptop's built-in one so your earpieces stay in stereo.", SetupFix.None));
        if (source is { IsVirtualCable: false } && (source.Id == a.Id || source.Id == b.Id))
        {
            var side = source.Id == a.Id ? "A" : "B";
            problems.Add(new($"NirSync can't delay Earpiece {side}, because Windows is playing straight to it. To adjust both, set Windows sound and \"Play audio from\" to your laptop speakers.", SetupFix.SoundSettings));
        }

        return problems.Count == 0
            ? None
            : new(string.Join("\n", problems.Select(p => p.Message)),
                problems.Select(p => p.Fix).FirstOrDefault(fix => fix != SetupFix.None));
    }
}
