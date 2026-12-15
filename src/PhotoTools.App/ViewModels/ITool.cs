namespace PhotoTools.App.ViewModels;

/// <summary>
/// A tool of the shell (time zone, GPS, …). The shell owns the browser (folder tree and filmstrip); the active tool gets
/// the filmstrip items and the selection and shows its state on the items.
/// </summary>
public interface ITool : IDisposable
{
    /// <summary>Stable id, stored in the settings.</summary>
    string Id { get; }

    /// <summary>Resource key of the tool's name.</summary>
    string TitleKey { get; }

    /// <summary>False for a tool that still brings its own folder tree (the folder tree and filmstrip are then hidden).</summary>
    bool UsesBrowser { get; }

    /// <summary>The tool became active: the filmstrip shows these items with this selection.</summary>
    void Activate(IReadOnlyList<MediaItemViewModel> items, IReadOnlyList<MediaItemViewModel> selection);

    /// <summary>Another tool became active; this one stops showing its state on the items.</summary>
    void Deactivate();

    /// <summary>The browser loaded another folder (or the filter changed).</summary>
    void OnItemsChanged(IReadOnlyList<MediaItemViewModel> items);

    void OnSelectionChanged(IReadOnlyList<MediaItemViewModel> selection);

    /// <summary>The settings window changed something (ExifTool path, backups, map provider, …).</summary>
    void OnSettingsChanged();

    /// <summary>Ctrl+S: start saving (each tool asks for confirmation first).</summary>
    void RequestSave();

    /// <summary>True while the tool holds changes that are not written yet.</summary>
    bool HasUnsavedChanges { get; }

    /// <summary>Raised after the tool wrote these files (the info panel reads them again).</summary>
    event EventHandler<IReadOnlyList<string>>? FilesWritten;
}
