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

    // ---- Shell ------------------------------------------------------------------------------------

    /// <summary>The active tool: "timezone", "gps", … (see the shell's tool list).</summary>
    public string SelectedToolId { get; set; } = "gps";

    /// <summary>Folder shown in the browser (filmstrip).</summary>
    public string BrowserFolder { get; set; } = string.Empty;

    /// <summary>Folders pinned at the top of the folder tree, in order.</summary>
    public List<string> FavoriteFolders { get; set; } = [];

    /// <summary>All / Photos / Videos.</summary>
    public MediaFilter MediaFilter { get; set; } = MediaFilter.All;

    /// <summary>Show a raw file and the JPEG with the same name as two filmstrip items (default: one item, like Lightroom).</summary>
    public bool ShowRawJpgSeparately { get; set; }

    /// <summary>Filmstrip height in pixels (thumbnail size follows it).</summary>
    public double FilmstripHeight { get; set; } = 170;

    /// <summary>Video extensions, comma separated.</summary>
    public string VideoExtensions { get; set; } = MediaTypes.DefaultVideoExtensions;

    /// <summary>Time zone tool: scan the folder with its subfolders instead of the filmstrip items.</summary>
    public bool TimeZoneIncludeSubfolders { get; set; }

    /// <summary>Address tool: keep address fields that already have a value (fill only empty ones).</summary>
    public bool AddressOnlyEmpty { get; set; } = true;

    /// <summary>Address tool: Nominatim server; empty means the public OpenStreetMap server.</summary>
    public string NominatimUrl { get; set; } = string.Empty;

    /// <summary>The keyword library: hierarchical paths "Places|Europe|Norway" (ancestors implied).</summary>
    public List<string> Keywords { get; set; } = [];

    /// <summary>Author / copyright / contact templates of the rating tool.</summary>
    public List<Metadata.MetadataTemplate> MetadataTemplates { get; set; } = [];

    // ---- Updates -----------------------------------------------------------------------------------

    /// <summary>The guided tour was shown (finished or closed) once; it no longer starts by itself.</summary>
    public bool TourShown { get; set; }

    /// <summary>The info panel under the folder tree is open.</summary>
    public bool InfoPanelExpanded { get; set; } = true;

    /// <summary>Ask GitHub at start (at most once a day) whether a newer release exists.</summary>
    public bool CheckForUpdates { get; set; } = true;

    /// <summary>When GitHub was last asked.</summary>
    public DateTime? LastUpdateCheckUtc { get; set; }

    /// <summary>A version the user chose to skip ("0.3.0"); it is not offered again.</summary>
    public string SkippedUpdateVersion { get; set; } = string.Empty;

    // ---- Import tool -------------------------------------------------------------------------------

    /// <summary>Last card folder imported from.</summary>
    public string ImportSource { get; set; } = string.Empty;

    /// <summary>Root the imported files go below; empty means the Pictures folder.</summary>
    public string ImportDestination { get; set; } = string.Empty;

    /// <summary>Folders below the destination, a date format with "/" between folders.</summary>
    public string ImportPattern { get; set; } = Import.ImportPlanner.DefaultPattern;

    /// <summary>Time zone the photos of the import were taken in.</summary>
    public string ImportZoneId { get; set; } = DefaultZone;

    /// <summary>Write the time zone offsets into the imported photos right after copying.</summary>
    public bool ImportWriteZone { get; set; } = true;

    // ---- GPS tool ---------------------------------------------------------------------------------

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
