using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using PhotoTools.Core.Localization;

namespace PhotoTools.Core.ExifTool;

/// <summary>Raised when ExifTool cannot be started (wrong path, not installed).</summary>
public sealed class ExifToolNotFoundException : Exception
{
    public ExifToolNotFoundException()
    {
    }

    public ExifToolNotFoundException(string message)
        : base(message)
    {
    }

    public ExifToolNotFoundException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>Which stream a log line came from.</summary>
public enum OutputKind
{
    StandardOutput,
    StandardError,
}

/// <summary>
/// Runs "exiftool -@ argfile". The argfile is UTF-8, one argument per line, and is deleted afterwards.
/// stdout and stderr are read asynchronously and concurrently so neither pipe can block the process.
/// </summary>
public sealed class ExifToolRunner
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    public ExifToolRunner(string exifToolPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(exifToolPath);
        ExifToolPath = ResolvePath(exifToolPath);
    }

    /// <summary>
    /// A bare program name ("exiftool.exe", the default) is first looked up next to the application, where the Windows
    /// release bundles ExifTool (exiftool\exiftool.exe with its exiftool_files folder); otherwise the system PATH is
    /// used. A path with a folder is used as it is.
    /// </summary>
    /// <param name="configured">The ExifTool setting.</param>
    /// <param name="baseDirectory">The application folder; default <see cref="AppContext.BaseDirectory"/>.</param>
    public static string ResolvePath(string configured, string? baseDirectory = null)
    {
        ArgumentNullException.ThrowIfNull(configured);
        if (configured.Length == 0 || Path.GetFileName(configured) != configured)
        {
            return configured;
        }

        baseDirectory ??= AppContext.BaseDirectory;
        foreach (var candidate in new[] { Path.Combine(baseDirectory, "exiftool", configured), Path.Combine(baseDirectory, configured) })
        {
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return configured;
    }

    public string ExifToolPath { get; }

    /// <summary>
    /// Runs the command. <paramref name="onLine"/> receives every stderr line, and every stdout line when
    /// <paramref name="echoStdout"/> is true (scan output is large JSON, so it is not echoed by default).
    /// </summary>
    public async Task<ExifToolResult> RunAsync(
        ExifToolCommand command,
        Action<OutputKind, string>? onLine = null,
        bool echoStdout = true,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        var argFile = await ArgFile.WriteTempAsync(command.ToArgFileLines(), cancellationToken).ConfigureAwait(false);
        try
        {
            return await RunArgFileAsync(argFile, onLine, echoStdout, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            TryDelete(argFile);
        }
    }

    /// <summary>Runs "exiftool -ver" and returns the version string, or null when ExifTool cannot be started.</summary>
    public async Task<string?> TryGetVersionAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var command = new ExifToolCommand(CoreStrings.CommandVersionTitle, [new ExifToolArgument("-ver", CoreStrings.ArgVersion)], []);
            var result = await RunAsync(command, null, false, cancellationToken).ConfigureAwait(false);
            return result.ExitCode == 0 ? result.StandardOutput.Trim() : null;
        }
        catch (ExifToolNotFoundException) { return null; }
    }

    private async Task<ExifToolResult> RunArgFileAsync(
        string argFile,
        Action<OutputKind, string>? onLine,
        bool echoStdout,
        CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = ExifToolPath,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = false,
            StandardOutputEncoding = Utf8NoBom,
            StandardErrorEncoding = Utf8NoBom,
        };
        startInfo.ArgumentList.Add("-@");
        startInfo.ArgumentList.Add(argFile);

        using var process = new Process { StartInfo = startInfo };
        try
        {
            if (!process.Start())
            {
                throw new ExifToolNotFoundException(Text.Format(CoreStrings.ExifToolNotStarted, ExifToolPath));
            }
        }
        catch (Win32Exception ex) { throw new ExifToolNotFoundException(Text.Format(CoreStrings.ExifToolNotStartedDetail, ExifToolPath, ex.Message), ex); }

        using var registration = cancellationToken.Register(() => TryKill(process));

        var stdoutTask = PumpAsync(process.StandardOutput, OutputKind.StandardOutput, echoStdout ? onLine : null);
        var stderrTask = PumpAsync(process.StandardError, OutputKind.StandardError, onLine);
        await Task.WhenAll(stdoutTask, stderrTask).ConfigureAwait(false);
        await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();

        return new ExifToolResult(process.ExitCode, await stdoutTask.ConfigureAwait(false), await stderrTask.ConfigureAwait(false));
    }

    private static async Task<string> PumpAsync(StreamReader reader, OutputKind stream, Action<OutputKind, string>? onLine)
    {
        var builder = new StringBuilder();
        while (await reader.ReadLineAsync().ConfigureAwait(false) is { } line)
        {
            builder.Append(line).Append('\n');
            onLine?.Invoke(stream, line);
        }

        return builder.ToString();
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (InvalidOperationException) { }
        catch (Win32Exception) { }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
