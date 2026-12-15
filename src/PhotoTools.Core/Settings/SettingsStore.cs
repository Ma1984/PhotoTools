using System.Text.Json;
using System.Text.Json.Serialization;
using PhotoTools.Core.Files;

namespace PhotoTools.Core.Settings;

/// <summary>
/// Loads and saves <see cref="AppSettings"/> as JSON in the user's app data directory:
/// %APPDATA%\PhotoTools\settings.json on Windows, ~/.config/PhotoTools/settings.json on Linux.
/// </summary>
public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public SettingsStore(string? filePath = null)
    {
        FilePath = filePath ?? DefaultPath();
    }

    public string FilePath { get; }

    public static string DefaultPath()
    {
        var baseDir = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.Create);
        if (string.IsNullOrEmpty(baseDir))
        {
            baseDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
        }

        return Path.Combine(baseDir, "PhotoTools", "settings.json");
    }

    /// <summary>Loads settings; returns defaults when the file is missing or unreadable.</summary>
    public AppSettings Load()
    {
        try
        {
            if (!File.Exists(FilePath))
            {
                return new AppSettings();
            }

            var settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), JsonOptions) ?? new AppSettings();
            // Re-create the dictionary with the platform path comparer (deserialization uses the default comparer).
            settings.FolderZones = new Dictionary<string, string>(settings.FolderZones ?? [], PathUtil.Comparer);
            settings.FavoriteFolders ??= [];
            if (settings.Theme == AppTheme.Lightroom)
            {
                // 0.2.0 had a separate Lightroom theme; its grey is now the dark theme.
                settings.Theme = AppTheme.Dark;
            }
            return settings;
        }
        catch (IOException) { return new AppSettings(); }
        catch (UnauthorizedAccessException) { return new AppSettings(); }
        catch (JsonException) { return new AppSettings(); }
    }

    /// <summary>Saves atomically (write temp file, then replace).</summary>
    public void Save(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var directory = Path.GetDirectoryName(FilePath)!;
        Directory.CreateDirectory(directory);
        var temp = FilePath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(settings, JsonOptions));
        File.Move(temp, FilePath, overwrite: true);
    }
}
