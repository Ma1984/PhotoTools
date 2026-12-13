namespace ExifOffsetTool.Core.Files;

/// <summary>
/// Detects OneDrive (cloud files API) online-only placeholders on Windows. Reading such a file would download it,
/// so they are skipped. The FileAttributes enum lacks some of these values, hence the raw constants and casts.
/// </summary>
public static class CloudFileDetector
{
    /// <summary>FILE_ATTRIBUTE_OFFLINE.</summary>
    public const int Offline = 0x1000;

    /// <summary>FILE_ATTRIBUTE_RECALL_ON_OPEN.</summary>
    public const int RecallOnOpen = 0x40000;

    /// <summary>FILE_ATTRIBUTE_RECALL_ON_DATA_ACCESS.</summary>
    public const int RecallOnDataAccess = 0x400000;

    private const int CloudMask = Offline | RecallOnOpen | RecallOnDataAccess;

    /// <summary>True when any of the online-only attributes is set. Pure function, usable in tests on any OS.</summary>
    public static bool IsOnlineOnly(FileAttributes attributes)
    {
        return ((int)attributes & CloudMask) != 0;
    }

    /// <summary>Checks a file on disk. Always false outside Windows.</summary>
    public static bool IsOnlineOnly(string path)
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        try
        {
            return IsOnlineOnly(File.GetAttributes(path));
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }
}
