using System.ComponentModel;
using System.Diagnostics;

namespace PhotoTools.Core.Platform;

/// <summary>Opens a file with the system's default application (a video in the default player).</summary>
public static class SystemOpener
{
    /// <summary>The process start info for opening <paramref name="path"/>; separate so it can be tested.</summary>
    public static ProcessStartInfo StartInfo(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (OperatingSystem.IsWindows())
        {
            return new ProcessStartInfo(path) { UseShellExecute = true };
        }

        var info = new ProcessStartInfo(OperatingSystem.IsMacOS() ? "open" : "xdg-open") { UseShellExecute = false };
        info.ArgumentList.Add(path);
        return info;
    }

    /// <summary>Opens the file. Returns an error message, or null on success.</summary>
    public static string? Open(string path)
    {
        try
        {
            using var process = Process.Start(StartInfo(path));
            return null;
        }
        catch (Win32Exception ex) { return ex.Message; }
        catch (InvalidOperationException ex) { return ex.Message; }
    }
}
