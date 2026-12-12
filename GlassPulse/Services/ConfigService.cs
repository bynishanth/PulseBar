using System.Text.Json;
using GlassPulse.Models;

namespace GlassPulse.Services;

public sealed class ConfigService
{
    private readonly string _configDirectory;
    private readonly string _configFilePath;

    public AppConfig Current { get; private set; }

    public ConfigService(string? customDirectory = null)
    {
        _configDirectory = customDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "GlassPulse");
        _configFilePath = Path.Combine(_configDirectory, "config.json");
        Current = Load();
    }

    public string ConfigFilePath => _configFilePath;

    public AppConfig Load()
    {
        try
        {
            if (File.Exists(_configFilePath))
            {
                string json = File.ReadAllText(_configFilePath);
                var loaded = JsonSerializer.Deserialize(json, AppConfigJsonContext.Default.AppConfig);
                if (loaded is not null)
                {
                    loaded.Normalize();
                    Current = loaded;
                    return loaded;
                }
            }
        }
        catch
        {
            // Fall back to defaults if config is corrupted or unreadable
        }

        var fallback = new AppConfig();
        fallback.Normalize();
        Current = fallback;
        Save();
        return fallback;
    }

    public void Save()
    {
        try
        {
            Current.Normalize();
            Directory.CreateDirectory(_configDirectory);
            string json = JsonSerializer.Serialize(Current, AppConfigJsonContext.Default.AppConfig);
            string tempPath = _configFilePath + ".tmp";
            File.WriteAllText(tempPath, json);
            File.Move(tempPath, _configFilePath, overwrite: true);
        }
        catch
        {
            // Never crash on config write failure
        }
    }
}
