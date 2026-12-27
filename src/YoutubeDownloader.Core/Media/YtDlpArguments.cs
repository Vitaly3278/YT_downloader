using YoutubeDownloader.Core.Formatting;
using YoutubeDownloader.Core.Models;
using YoutubeDownloader.Core.Progress;

namespace YoutubeDownloader.Core.Media;

/// <summary>Everything yt-dlp needs to perform one download, already resolved by the app.</summary>
public sealed record DownloadJob(
    string Url,
    DownloadFormat Format,
    VideoQuality Quality,
    int Mp3BitrateKbps,
    CodecPreference Codec,
    string OutputDirectory,
    string OutputBaseName,
    bool EmbedThumbnail,
    bool EmbedMetadata,
    string? FfmpegLocation,
    string? CookiesPath);

/// <summary>Single source of truth for command-line arguments (used by the client and unit tests).</summary>
public static class YtDlpArguments
{
    public const string ProgressTemplate =
        "download:PROGRESS|%(progress.status)s|%(progress.downloaded_bytes)s|%(progress.total_bytes_estimate)s|%(progress.speed)s|%(progress.eta)s|%(progress._percent_str)s";

    public static IReadOnlyList<string> VideoInfo(string url, string? cookiesPath = null)
    {
        var args = CommonInfoArgs(cookiesPath);
        args.Add("--dump-single-json");
        args.Add("--no-playlist");
        args.Add(url);
        return args;
    }

    public static IReadOnlyList<string> PlaylistInfo(string url, string? cookiesPath = null)
    {
        var args = CommonInfoArgs(cookiesPath);
        args.Add("--dump-single-json");
        args.Add("--flat-playlist");
        args.Add(url);
        return args;
    }

    public static IReadOnlyList<string> Download(DownloadJob job)
    {
        var args = new List<string>
        {
            "--ignore-config",
            "--no-warnings",
            "--no-color",
            "--newline",
            "--progress",
            "--no-playlist",
            "--no-mtime",
            "--retries", "5",
            "--fragment-retries", "5",
            "--socket-timeout", "20",
        };

        if (job.Format == DownloadFormat.Mp3)
        {
            args.Add("-f");
            args.Add("ba/b");
            args.Add("-x");
            args.Add("--audio-format");
            args.Add("mp3");
            args.Add("--audio-quality");
            args.Add($"{ResolveBitrate(job.Mp3BitrateKbps)}K");
            if (job.EmbedThumbnail)
            {
                args.Add("--embed-thumbnail");
                args.Add("--convert-thumbnails");
                args.Add("jpg");
            }
        }
        else
        {
            args.Add("-f");
            args.Add(FormatSelector(job.Format, job.Quality, job.Codec));
            args.Add("--merge-output-format");
            args.Add("mp4");
            args.Add("--remux-video");
            args.Add("mp4");
            if (job.EmbedThumbnail)
            {
                args.Add("--embed-thumbnail");
            }
        }

        if (job.EmbedMetadata)
        {
            args.Add("--embed-metadata");
        }

        if (!string.IsNullOrWhiteSpace(job.FfmpegLocation))
        {
            args.Add("--ffmpeg-location");
            args.Add(job.FfmpegLocation);
        }

        if (!string.IsNullOrWhiteSpace(job.CookiesPath))
        {
            args.Add("--cookies");
            args.Add(job.CookiesPath);
        }

        args.Add("--progress-template");
        args.Add(ProgressTemplate);
        args.Add("--print");
        args.Add("after_move:" + ProgressParser.FinalFileMarker + "%(filepath)s");
        args.Add("-P");
        args.Add(job.OutputDirectory);
        args.Add("-o");
        args.Add(FileNamingService.EscapeYtDlpTemplate(job.OutputBaseName) + ".%(ext)s");
        args.Add(job.Url);
        return args;
    }

    /// <summary>A yt-dlp format expression. Height limits fall back to the best lower quality, never to a worse file type needlessly.</summary>
    public static string FormatSelector(DownloadFormat format, VideoQuality quality, CodecPreference codec)
    {
        if (format == DownloadFormat.Mp3)
        {
            return "ba/b";
        }

        var height = quality.ToHeight();
        var heightClause = height is null ? string.Empty : $"[height<={height}]";
        if (codec == CodecPreference.Compatible)
        {
            return $"bv*[ext=mp4][vcodec^=avc1]{heightClause}+ba[ext=m4a]/" +
                   $"b[ext=mp4][vcodec^=avc1]{heightClause}/" +
                   $"bv*{heightClause}+ba/b{heightClause}";
        }

        return $"bv*{heightClause}+ba/b{heightClause}";
    }

    private static List<string> CommonInfoArgs(string? cookiesPath)
    {
        var args = new List<string>
        {
            "--ignore-config",
            "--no-warnings",
            "--no-color",
            "--skip-download",
        };
        if (!string.IsNullOrWhiteSpace(cookiesPath))
        {
            args.Add("--cookies");
            args.Add(cookiesPath);
        }

        return args;
    }

    private static int ResolveBitrate(int value) =>
        AppSettings.ValidMp3Bitrates.Contains(value) ? value : 320;
}

