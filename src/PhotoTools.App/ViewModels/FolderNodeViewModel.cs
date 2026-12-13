using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using PhotoTools.Core.Browse;
using PhotoTools.Core.Files;

namespace PhotoTools.App.ViewModels;

/// <summary>
/// A folder in the lazy-loaded tree. Children are read from disk when the node is first expanded.
/// Checking a folder includes it and all subfolders; descendants then show as checked and disabled.
/// </summary>
public sealed partial class FolderNodeViewModel : ObservableObject
{
    private static readonly EnumerationOptions DirectoryOptions = new()
    {
        IgnoreInaccessible = true,
        RecurseSubdirectories = false,
        AttributesToSkip = FileAttributes.Hidden | FileAttributes.System,
    };

    private readonly TreeState _state;
    private bool _childrenLoaded;

    public FolderNodeViewModel(string path, FolderNodeViewModel? parent, TreeState state)
    {
        Path = PathUtil.Normalize(path);
        Parent = parent;
        _state = state;
        Name = parent is null ? Path : System.IO.Path.GetFileName(Path);
        if (HasSubdirectories(Path))
        {
            Children.Add(CreatePlaceholder(this, state));
        }
    }

    /// <summary>A top-level node of the shell's folder tree (favorite, user folder or drive).</summary>
    public FolderNodeViewModel(FolderRoot root, TreeState state)
        : this(root?.Path ?? throw new ArgumentNullException(nameof(root)), null, state)
    {
        Name = root.Name;
        RootKind = root.Kind;
    }

    private FolderNodeViewModel(FolderNodeViewModel parent, TreeState state)
    {
        Path = string.Empty;
        Name = Localization.Loc.Instance["FolderLoading"];
        Parent = parent;
        _state = state;
        IsPlaceholder = true;
        _childrenLoaded = true;
    }

    public string Path { get; }

    public string Name { get; private set; }

    public FolderNodeViewModel? Parent { get; }

    /// <summary>Set on top-level nodes of the shell's tree.</summary>
    public FolderRootKind? RootKind { get; }

    public bool IsFavorite => RootKind == FolderRootKind.Favorite;

    /// <summary>Icon in front of a top-level node.</summary>
    public string Glyph => RootKind switch
    {
        FolderRootKind.Favorite => "★",
        FolderRootKind.Drive => "🖴",
        FolderRootKind.UserFolder => "📁",
        _ => string.Empty,
    };

    public bool HasGlyph => RootKind is not null;

    public bool IsPlaceholder { get; }

    public ObservableCollection<FolderNodeViewModel> Children { get; } = [];

    [ObservableProperty]
    public partial bool IsExpanded { get; set; }

    /// <summary>The folder's own check mark (persisted).</summary>
    public bool IsOwnChecked => !IsPlaceholder && _state.CheckedFolders.Contains(Path);

    /// <summary>True when an ancestor is checked: this folder is included and its checkbox is disabled.</summary>
    public bool IsInheritedChecked => Parent is not null && (Parent.IsOwnChecked || Parent.IsInheritedChecked);

    /// <summary>What the checkbox shows.</summary>
    public bool IsChecked
    {
        get => IsOwnChecked || IsInheritedChecked;
        set
        {
            if (IsPlaceholder || IsInheritedChecked || value == IsOwnChecked)
            {
                return;
            }

            if (value)
            {
                _state.CheckedFolders.Add(Path);
            }
            else
            {
                _state.CheckedFolders.Remove(Path);
            }

            RefreshCheckState();
            _state.RaiseChanged();
        }
    }

    public bool IsCheckEnabled => !IsPlaceholder && !IsInheritedChecked;

    /// <summary>Explicit zone of this folder, or null when it inherits.</summary>
    public string? ExplicitZone => IsPlaceholder ? null : _state.FolderZones.GetValueOrDefault(Path);

    /// <summary>Label next to the folder name, e.g. "[Asia/Kolkata]".</summary>
    public string ZoneLabel => ExplicitZone is { } zone ? $"[{zone}]" : string.Empty;

    public bool HasExplicitZone => ExplicitZone is not null;

    public void SetExplicitZone(string? zoneId)
    {
        if (string.IsNullOrWhiteSpace(zoneId))
        {
            _state.FolderZones.Remove(Path);
        }
        else
        {
            _state.FolderZones[Path] = zoneId;
        }

        OnPropertyChanged(nameof(ExplicitZone));
        OnPropertyChanged(nameof(ZoneLabel));
        OnPropertyChanged(nameof(HasExplicitZone));
        _state.RaiseChanged();
    }

    /// <summary>Re-evaluates checkbox state for this node and all loaded descendants.</summary>
    public void RefreshCheckState()
    {
        OnPropertyChanged(nameof(IsChecked));
        OnPropertyChanged(nameof(IsCheckEnabled));
        foreach (var child in Children)
        {
            child.RefreshCheckState();
        }
    }

    /// <summary>Re-evaluates zone labels for this node and all loaded descendants.</summary>
    /// <summary>Re-reads localized texts after a language change (only the "Loading…" placeholder has one).</summary>
    public void RefreshTexts()
    {
        if (IsPlaceholder)
        {
            Name = Localization.Loc.Instance["FolderLoading"];
            OnPropertyChanged(nameof(Name));
        }

        foreach (var child in Children)
        {
            child.RefreshTexts();
        }
    }

    public void RefreshZone()
    {
        OnPropertyChanged(nameof(ExplicitZone));
        OnPropertyChanged(nameof(ZoneLabel));
        OnPropertyChanged(nameof(HasExplicitZone));
        foreach (var child in Children)
        {
            child.RefreshZone();
        }
    }

    partial void OnIsExpandedChanged(bool value)
    {
        if (value)
        {
            EnsureChildrenLoaded();
        }
    }

    /// <summary>Expands the nodes down to <paramref name="path"/> and returns its node, or null when it is not below this node.</summary>
    public FolderNodeViewModel? ExpandTo(string path)
    {
        if (IsPlaceholder || string.IsNullOrWhiteSpace(path) || !PathUtil.IsSameOrUnder(path, Path))
        {
            return null;
        }

        if (PathUtil.Comparer.Equals(PathUtil.Normalize(path), Path))
        {
            return this;
        }

        IsExpanded = true;
        EnsureChildrenLoaded();
        foreach (var child in Children)
        {
            if (child.ExpandTo(path) is { } found)
            {
                return found;
            }
        }

        // The folder is not listed (hidden, like AppData on Windows): add it so the tree can still show where we are.
        var relative = System.IO.Path.GetRelativePath(Path, PathUtil.Normalize(path));
        var next = System.IO.Path.Combine(Path, relative.Split(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar)[0]);
        if (!Directory.Exists(next))
        {
            return null;
        }

        var added = new FolderNodeViewModel(next, this, _state);
        Children.Add(added);
        return added.ExpandTo(path);
    }

    /// <summary>Loads real children, replacing the placeholder.</summary>
    public void EnsureChildrenLoaded()
    {
        if (_childrenLoaded)
        {
            return;
        }

        _childrenLoaded = true;
        Children.Clear();
        foreach (var directory in ListSubdirectories(Path))
        {
            Children.Add(new FolderNodeViewModel(directory, this, _state));
        }
    }

    private static FolderNodeViewModel CreatePlaceholder(FolderNodeViewModel parent, TreeState state)
    {
        return new FolderNodeViewModel(parent, state);
    }

    private static bool HasSubdirectories(string path)
    {
        try
        {
            return Directory.EnumerateDirectories(path, "*", DirectoryOptions).Any();
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    private static List<string> ListSubdirectories(string path)
    {
        try
        {
            var list = Directory.EnumerateDirectories(path, "*", DirectoryOptions).ToList();
            list.Sort(StringComparer.CurrentCultureIgnoreCase);
            return list;
        }
        catch (IOException) { return []; }
        catch (UnauthorizedAccessException) { return []; }
    }
}
