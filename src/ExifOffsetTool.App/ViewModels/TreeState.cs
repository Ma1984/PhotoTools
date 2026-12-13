using ExifOffsetTool.Core.Files;

namespace ExifOffsetTool.App.ViewModels;

/// <summary>State shared by all folder nodes: explicit zones and checked folders (both keyed by absolute path).</summary>
public sealed class TreeState
{
    public TreeState(IDictionary<string, string> folderZones, IEnumerable<string> checkedFolders)
    {
        FolderZones = new Dictionary<string, string>(folderZones, PathUtil.Comparer);
        CheckedFolders = new HashSet<string>(checkedFolders, PathUtil.Comparer);
    }

    public Dictionary<string, string> FolderZones { get; }

    public HashSet<string> CheckedFolders { get; }

    /// <summary>Raised when a zone or a check mark changes, so the main view model can re-plan and save.</summary>
    public event EventHandler? Changed;

    public void RaiseChanged()
    {
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
