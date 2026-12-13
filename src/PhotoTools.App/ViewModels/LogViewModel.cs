using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PhotoTools.Core.ExifTool;

namespace PhotoTools.App.ViewModels;

/// <summary>The application log shared by all tools: ExifTool output and what the tools did. Shown in the log window.</summary>
public sealed partial class LogViewModel : ObservableObject
{
    private const int MaxLines = 10_000;

    public ObservableCollection<string> Lines { get; } = [];

    /// <summary>The newest line, for the status bar.</summary>
    [ObservableProperty]
    public partial string LastLine { get; set; } = string.Empty;

    /// <summary>Adds a line (UI thread).</summary>
    public void Add(string line)
    {
        var text = $"{DateTime.Now:HH:mm:ss}  {line}";
        Lines.Add(text);
        while (Lines.Count > MaxLines)
        {
            Lines.RemoveAt(0);
        }

        LastLine = line;
    }

    /// <summary>For ExifTool output that arrives on worker threads.</summary>
    public void AddFromWorker(OutputKind kind, string line)
    {
        var text = kind == OutputKind.StandardError ? $"[stderr] {line}" : line;
        Dispatcher.UIThread.Post(() => Add(text));
    }

    [RelayCommand]
    private void Clear()
    {
        Lines.Clear();
        LastLine = string.Empty;
    }
}
