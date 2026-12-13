using PhotoTools.Core.Files;
using PhotoTools.Core.Gps;
using PhotoTools.Core.Media;
using PhotoTools.Core.Localization;
using PhotoTools.Core.Model;

namespace PhotoTools.Core.Settings;

/// <summary>Persisted user settings, including per-folder zones.</summary>
public sealed class AppSettings
{
    public const string DefaultZone = "Europe/Prague";

    /// <summary>UI language. Default: follow the operating system.</summary>
    public AppLanguage Language { get; set; } = AppLanguage.System;

    /// <summary>Color theme. Default: follow the operating system.</summary>
    public AppTheme Theme { get; set; } = AppTheme.System;

    public string ExifToolPath { get; set; } = OperatingSystem.IsWindows() ? "exiftool.exe" : "exiftool";

    public string RootFolder { get; set; } = string.Empty;

    public string Extensions { get; set; } = ExtensionFilter.DefaultExtensions;

    public string DefaultZoneId { get; set; } = DefaultZone;

    public AmbiguousTimePolicy AmbiguousPolicy { get; set; } = AmbiguousTimePolicy.Skip;

    /// <summary>Keep ExifTool's _original backups (i.e. do NOT pass -overwrite_original). Default on.</summary>
    public bool KeepBackups { get; set; } = true;

    /// <summary>Pass -P. Default on.</summary>
    public bool PreserveModificationTime { get; set; } = true;

    /// <summary>Skip OneDrive online-only files (Windows). Default on.</summary>
    public bool SkipCloudOnly { get; set; } = true;

    /// <summary>Explicit zones keyed by absolute folder path.</summary>
    public Dictionary<string, string> FolderZones { get; set; } = new(PathUtil.Comparer);

    /// <summary>Checked folders (absolute paths) of the last session.</summary>
    public List<string> CheckedFolders { get; set; } = [];

    // ---- GPS mode ---------------------------------------------------------------------------------

    /// <summary>0 = time zone tool, 1 = GPS tool. Replaced by the shell's tool switch later.</summary>
    public int SelectedTool { get; set; }

    /// <summary>Root of the GPS mode folder tree (empty: same as <see cref="RootFolder"/>).</summary>
    public string GpsRootFolder { get; set; } = string.Empty;

    /// <summary>Folder whose files the GPS mode shows.</summary>
    public string GpsFolder { get; set; } = string.Empty;

    public MediaFilter GpsMediaFilter { get; set; } = MediaFilter.All;

    /// <summary>Video extensions, comma separated.</summary>
    public string VideoExtensions { get; set; } = MediaTypes.DefaultVideoExtensions;

    /// <summary>Map provider id: one of <see cref="MapProviders.BuiltIn"/> or <see cref="MapProviders.CustomId"/>.</summary>
    public string MapProviderId { get; set; } = MapProviders.OpenStreetMapId;

    public string MapCustomUrlTemplate { get; set; } = string.Empty;

    public string MapCustomAttribution { get; set; } = string.Empty;

    /// <summary>Last map view (Prague by default).</summary>
    public double MapLatitude { get; set; } = 50.0875;

    public double MapLongitude { get; set; } = 14.4214;

    public double MapZoom { get; set; } = 5;

    public WriteOptions ToWriteOptions()
    {
        return new WriteOptions(PreserveModificationTime, OverwriteOriginal: !KeepBackups);
    }
}
