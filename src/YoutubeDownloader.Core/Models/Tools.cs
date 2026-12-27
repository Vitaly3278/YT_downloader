namespace YoutubeDownloader.Core.Models;

/// <summary>
/// Resolved executable paths and, optionally, how to launch yt-dlp.
/// Python mode uses the interpreter as YtDlpPath, PrefixArgs = ["-m", "yt_dlp"] and PYTHONPATH in Environment.
/// </summary>
public sealed record ToolPaths(
    string? YtDlpPath,
    string? FfmpegPath,
    IReadOnlyList<string>? YtDlpPrefixArgs = null,
    IReadOnlyDictionary<string, string>? YtDlpEnvironment = null)
{
    public bool HasYtDlp => !string.IsNullOrEmpty(YtDlpPath);
    public bool HasFfmpeg => !string.IsNullOrEmpty(FfmpegPath);
    public bool IsPythonMode => YtDlpPrefixArgs is { Count: > 0 };
}

public sealed record ToolStatus(
    bool YtDlpAvailable,
    string? YtDlpPath,
    string? YtDlpVersion,
    bool FfmpegAvailable,
    string? FfmpegPath,
    string? FfmpegVersion)
{
    public bool AllAvailable => YtDlpAvailable && FfmpegAvailable;
}
