using CommunityToolkit.Mvvm.Input;
using PhotoTools.App.Localization;
using PhotoTools.Core.ExifTool;

namespace PhotoTools.App.ViewModels;

/// <summary>Preview of one ExifTool invocation, built from the same command object that is executed.</summary>
public sealed partial class CommandPreviewViewModel
{
    private const int FilePreviewCount = 3;
    private readonly Func<string, Task> _copy;
    private readonly string _argFileText;

    public CommandPreviewViewModel(ExifToolCommand command, string exifToolPath, Func<string, Task> copy, string? note = null)
    {
        ArgumentNullException.ThrowIfNull(command);
        _copy = copy;
        Title = note is null
            ? Loc.Format("PreviewTitleFiles", command.Title, command.Files.Count)
            : Loc.Format("PreviewTitleNote", command.Title, note);
        Invocation = Loc.Format("PreviewInvocation", exifToolPath);
        Arguments = command.Arguments;
        var shown = command.Files.Take(FilePreviewCount).ToList();
        var more = command.Files.Count - shown.Count;
        FilesPreview = string.Join(Environment.NewLine, shown) + (more > 0 ? Environment.NewLine + Loc.Format("PreviewMoreFiles", more) : string.Empty);
        _argFileText = command.ToArgFileText();
    }

    public string Title { get; }

    public string Invocation { get; }

    public IReadOnlyList<ExifToolArgument> Arguments { get; }

    public string FilesPreview { get; }

    [RelayCommand]
    private Task CopyArgFileAsync()
    {
        return _copy(_argFileText);
    }
}
