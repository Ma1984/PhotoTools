using Avalonia.Input;

namespace PhotoTools.App.Views;

/// <summary>Drag and drop formats shared by the filmstrip (source) and the tools (targets).</summary>
public static class DragFormats
{
    /// <summary>In-process: newline separated paths of every file of the dragged filmstrip items.</summary>
    public static DataFormat<string> Files { get; } = DataFormat.CreateInProcessFormat<string>("PhotoTools.Files");
}
