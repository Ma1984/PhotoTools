using System.ComponentModel;
using System.Diagnostics;

namespace PhotoTools.Core.Thumbnails;

/// <summary>
/// Video thumbnails through ffmpeg when it is installed (Linux; also used on Windows when the shell has no thumbnail).
/// ffmpeg is never bundled: without it videos show a video icon.
/// </summary>
public sealed class VideoFrames
{
    public VideoFrames(string ffmpegPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ffmpegPath);
        FfmpegPath = ffmpegPath;
    }

    public string FfmpegPath { get; }

    /// <summary>ffmpeg on the PATH, or null.</summary>
    public static VideoFrames? TryCreate()
    {
        return ExecutableLocator.Find("ffmpeg") is { } path ? new VideoFrames(path) : null;
    }

    /// <summary>Arguments: one frame about a second in (or the first frame of a shorter video), scaled to the width, as JPEG on stdout.</summary>
    public static IReadOnlyList<string> BuildArguments(string videoPath, int width)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(videoPath);
        return
        [
            "-hide_banner", "-loglevel", "error", "-nostdin",
            // -sseof is not used: it fails on streams without duration. "thumbnail" picks a representative frame of the first ones.
            "-i", videoPath,
            "-vf", $"thumbnail=25,scale={width}:-2",
            "-frames:v", "1",
            "-f", "image2pipe", "-c:v", "mjpeg", "-q:v", "4",
            "-",
        ];
    }

    /// <summary>A JPEG frame, or null when ffmpeg fails (unknown codec, broken file).</summary>
    public async Task<byte[]?> ExtractAsync(string videoPath, int width, CancellationToken cancellationToken = default)
    {
        var info = new ProcessStartInfo(FfmpegPath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in BuildArguments(videoPath, width))
        {
            info.ArgumentList.Add(argument);
        }

        using var process = new Process { StartInfo = info };
        try
        {
            if (!process.Start())
            {
                return null;
            }
        }
        catch (Win32Exception) { return null; }

        using var registration = cancellationToken.Register(() =>
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException) { }
            catch (Win32Exception) { }
        });
        using var output = new MemoryStream();
        var copy = process.StandardOutput.BaseStream.CopyToAsync(output, CancellationToken.None);
        var errors = process.StandardError.ReadToEndAsync(CancellationToken.None);
        await Task.WhenAll(copy, errors).ConfigureAwait(false);
        await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        return process.ExitCode == 0 && output.Length > 0 ? output.ToArray() : null;
    }
}
