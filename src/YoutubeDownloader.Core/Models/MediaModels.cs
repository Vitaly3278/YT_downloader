namespace YoutubeDownloader.Core.Models;

public sealed class VideoMetadata
{
    public string VideoId { get; set; } = "";
    public string Title { get; set; } = "";
    public string Channel { get; set; } = "";
    public string Artist { get; set; } = "";
    public string Url { get; set; } = "";
    public string ThumbnailUrl { get; set; } = "";
    public double DurationSeconds { get; set; }
    public int? MaxHeight { get; set; }
    public bool IsLive { get; set; }
    public bool IsAvailable { get; set; } = true;
    public string? UnavailableReason { get; set; }
    public string? PlaylistTitle { get; set; }
    public string? PlaylistId { get; set; }
    public int PlaylistIndex { get; set; }
}

public sealed class PlaylistMetadata
{
    public string PlaylistId { get; set; } = "";
    public string Title { get; set; } = "Плейлист";
    public string Channel { get; set; } = "";
    public string Url { get; set; } = "";
    public List<VideoMetadata> Entries { get; set; } = new();
}

public sealed record DownloadError(
    ErrorCategory Category,
    string Title,
    string Message,
    string? Technical = null);

public sealed record MetadataResult<T>(
    bool Success,
    T? Value,
    DownloadError? Error = null)
{
    public static MetadataResult<T> Ok(T value) => new(true, value);

    public static MetadataResult<T> Fail(DownloadError error) => new(false, default, error);
}

/// <summary>A fully resolved request produced by the preview page and handed to the download queue.</summary>
public sealed record DownloadRequest(
    string Url,
    string VideoId,
    string Title,
    string Channel,
    double DurationSeconds,
    string ThumbnailUrl,
    DownloadFormat Format,
    VideoQuality Quality,
    int Mp3BitrateKbps,
    string? PlaylistTitle,
    int PlaylistIndex,
    string? Artist = null);

public sealed record BatchOptions(
    string OutputRoot,
    string FilenameTemplate,
    CodecPreference CodecPreference,
    bool EmbedThumbnail,
    bool EmbedMetadata,
    bool PlaylistSubfolder);

public sealed class DownloadTask
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid BatchId { get; set; }
    public string BatchTitle { get; set; } = "";

    public string VideoId { get; set; } = "";
    public string Url { get; set; } = "";
    public string Title { get; set; } = "";
    public string Channel { get; set; } = "";
    public string Artist { get; set; } = "";
    public double DurationSeconds { get; set; }
    public string ThumbnailUrl { get; set; } = "";
    public string? PlaylistTitle { get; set; }
    public int PlaylistIndex { get; set; }

    public DownloadFormat Format { get; set; }
    public VideoQuality Quality { get; set; }
    public int Mp3BitrateKbps { get; set; } = 320;
    public CodecPreference CodecPreference { get; set; }
    public bool EmbedThumbnail { get; set; }
    public bool EmbedMetadata { get; set; }

    public string OutputDirectory { get; set; } = "";
    public string OutputBaseName { get; set; } = "";

    public DownloadStatus Status { get; set; } = DownloadStatus.Queued;
    public double ProgressPercent { get; set; }
    public double? SpeedBytesPerSecond { get; set; }
    public double? EtaSeconds { get; set; }

    public ErrorCategory ErrorCategory { get; set; }
    public string? ErrorTitle { get; set; }
    public string? ErrorMessage { get; set; }
    public string? ErrorTechnical { get; set; }

    public int Attempts { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public DateTime? FinishedAt { get; set; }
    public long? FileSizeBytes { get; set; }
    public string? FinalPath { get; set; }
}
