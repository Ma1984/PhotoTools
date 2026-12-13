namespace ExifOffsetTool.Core.ExifTool;

/// <summary>Exit code and captured output of one ExifTool run.</summary>
public sealed record ExifToolResult(int ExitCode, string StandardOutput, string StandardError);
