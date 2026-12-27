namespace YoutubeDownloader.Core.Models;

public enum DownloadFormat
{
    Mp3,
    Mp4,
}

public enum VideoQuality
{
    Best,
    P2160,
    P1440,
    P1080,
    P720,
    P480,
    P360,
}

public enum CodecPreference
{
    Compatible,
    MaxQuality,
}

public enum DownloadStatus
{
    Queued,
    Downloading,
    Processing,
    Completed,
    Failed,
    Canceled,
    Interrupted,
}

public enum LinkKind
{
    Video,
    Playlist,
    Channel,
    Invalid,
}

public enum ErrorCategory
{
    None,
    InvalidUrl,
    UnsupportedSite,
    Unavailable,
    AgeRestricted,
    AuthenticationRequired,
    RegionBlocked,
    Network,
    Disk,
    MissingTool,
    OutdatedTool,
    FormatUnavailable,
    ConversionFailed,
    Canceled,
    Unknown,
}

public static class DownloadStatusExtensions
{
    /// <summary>Terminal states are states in which no process is running and the task will not continue by itself.</summary>
    public static bool IsTerminal(this DownloadStatus status) =>
        status is DownloadStatus.Completed or DownloadStatus.Failed or DownloadStatus.Canceled or DownloadStatus.Interrupted;

    public static bool IsActive(this DownloadStatus status) =>
        status is DownloadStatus.Queued or DownloadStatus.Downloading or DownloadStatus.Processing;
}

