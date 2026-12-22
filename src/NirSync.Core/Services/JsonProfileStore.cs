using System.Text.Json;
using NirSync.Core.Interfaces;
using NirSync.Core.Models;

namespace NirSync.Core.Services;

/// <summary>
/// Thread-safe JSON persistence for saved earpiece pair profiles and app settings.
/// </summary>
public sealed class JsonProfileStore : IProfileStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly object _lock = new();
    private readonly string _profilesPath;
    private readonly string _settingsPath;

    public JsonProfileStore(string? storageDirectory = null)
    {
        var dir = storageDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "NirSync");

        Directory.CreateDirectory(dir);
        _profilesPath = Path.Combine(dir, "profiles.json");
        _settingsPath = Path.Combine(dir, "settings.json");
    }

    public IReadOnlyList<PairProfile> LoadProfiles()
    {
        lock (_lock)
        {
            if (!File.Exists(_profilesPath))
                return [];

            try
            {
                var json = File.ReadAllText(_profilesPath);
                return JsonSerializer.Deserialize<List<PairProfile>>(json, JsonOptions) ?? [];
            }
            catch
            {
                return [];
            }
        }
    }

    public void SaveProfile(PairProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);

        lock (_lock)
        {
            var profiles = LoadProfiles().ToList();
            var idx = profiles.FindIndex(p => string.Equals(p.Id, profile.Id, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0)
                profiles[idx] = profile;
            else
                profiles.Add(profile);

            var tmpPath = _profilesPath + ".tmp";
            File.WriteAllText(tmpPath, JsonSerializer.Serialize(profiles, JsonOptions));
            File.Move(tmpPath, _profilesPath, overwrite: true);
        }
    }

    public bool DeleteProfile(string profileId)
    {
        lock (_lock)
        {
            var profiles = LoadProfiles().ToList();
            var removed = profiles.RemoveAll(p => string.Equals(p.Id, profileId, StringComparison.OrdinalIgnoreCase)) > 0;
            if (removed)
            {
                var tmpPath = _profilesPath + ".tmp";
                File.WriteAllText(tmpPath, JsonSerializer.Serialize(profiles, JsonOptions));
                File.Move(tmpPath, _profilesPath, overwrite: true);
            }
            return removed;
        }
    }

    public AppSettings LoadSettings()
    {
        lock (_lock)
        {
            if (!File.Exists(_settingsPath))
                return new AppSettings();

            try
            {
                var json = File.ReadAllText(_settingsPath);
                return JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
            }
            catch
            {
                return new AppSettings();
            }
        }
    }

    public void SaveSettings(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        lock (_lock)
        {
            var tmpPath = _settingsPath + ".tmp";
            File.WriteAllText(tmpPath, JsonSerializer.Serialize(settings, JsonOptions));
            File.Move(tmpPath, _settingsPath, overwrite: true);
        }
    }
}
