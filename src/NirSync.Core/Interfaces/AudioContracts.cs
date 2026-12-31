using NirSync.Core.Models;

namespace NirSync.Core.Interfaces;

public interface IDeviceService : IDisposable
{
    IReadOnlyList<AudioDeviceInfo> GetRenderDevices();
    IReadOnlyList<AudioDeviceInfo> GetCaptureDevices();
    AudioDeviceInfo? GetDefaultRenderDevice();
    AudioDeviceInfo? GetDefaultCaptureDevice();
    event EventHandler? DevicesChanged;
}

public interface IAudioEngine : IDisposable
{
    bool IsRunning { get; }
    int OutputCount { get; }

    double DelayAMs { get; set; }
    double DelayBMs { get; set; }
    float VolumeA { get; set; }
    float VolumeB { get; set; }
    bool MutedA { get; set; }
    bool MutedB { get; set; }
    float BalanceA { get; set; }
    float BalanceB { get; set; }

    void Start(string captureDeviceId, string deviceAId, string deviceBId, bool useLoopbackCapture = true, int bufferLatencyMs = 60);
    void Start(string captureDeviceId, IReadOnlyList<string> outputDeviceIds, bool useLoopbackCapture = true, int bufferLatencyMs = 60);
    void Stop();

    void SetDelay(int index, double delayMs);
    void SetVolume(int index, float volume);
    void SetMuted(int index, bool muted);
    void SetBalance(int index, float balance);
    void AddOutput(string deviceId, double delayMs = 0, float volume = 1.0f, bool muted = false, float balance = 0f);
    void RemoveOutput(int index);

    event EventHandler<AudioTelemetry>? TelemetryUpdated;
    event EventHandler<string>? StatusChanged;
    event EventHandler<string>? DeviceLost;
}

public interface ISyncService
{
    Task<SyncResult> RunCalibrationAsync(
        string deviceAId,
        string deviceBId,
        string micDeviceId,
        int trialsPerDevice = 4,
        IProgress<CalibrationProgress>? progress = null,
        CancellationToken cancellationToken = default);

    Task<MultiSyncResult> RunMultiCalibrationAsync(
        IReadOnlyList<string> deviceIds,
        string micDeviceId,
        int trialsPerDevice = 4,
        IProgress<CalibrationProgress>? progress = null,
        CancellationToken cancellationToken = default);
}

public interface IProfileStore
{
    IReadOnlyList<PairProfile> LoadProfiles();
    void SaveProfile(PairProfile profile);
    bool DeleteProfile(string profileId);
    AppSettings LoadSettings();
    void SaveSettings(AppSettings settings);
}
