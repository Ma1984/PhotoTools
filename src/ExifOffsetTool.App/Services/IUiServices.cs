namespace ExifOffsetTool.App.Services;

/// <summary>Window-bound services the view models need (pickers, clipboard), implemented by the main window.</summary>
public interface IUiServices
{
    Task<string?> PickFolderAsync(string title);

    Task<string?> PickFileAsync(string title);

    Task CopyToClipboardAsync(string text);
}
