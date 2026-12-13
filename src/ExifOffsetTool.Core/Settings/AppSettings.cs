using ExifOffsetTool.Core.Files;
using ExifOffsetTool.Core.Model;

namespace ExifOffsetTool.Core.Settings;

/// <summary>Persisted user settings, including per-folder zones.</summary>
public sealed class AppSettings
{
    public const string DefaultZone = "Europe/Prague";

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

    public WriteOptions ToWriteOptions()
    {
        return new WriteOptions(PreserveModificationTime, OverwriteOriginal: !KeepBackups);
    }
}
