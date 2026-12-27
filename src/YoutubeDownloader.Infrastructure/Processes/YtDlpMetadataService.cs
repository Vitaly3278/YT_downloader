using System.ComponentModel;
using System.Text.Json;
using YoutubeDownloader.Core.Errors;
using YoutubeDownloader.Core.Media;
using YoutubeDownloader.Core.Models;
using YoutubeDownloader.Infrastructure.Logging;

namespace YoutubeDownloader.Infrastructure.Processes;

/// <summary>Fetches and parses video/playlist metadata, converting every failure into a friendly result.</summary>
public sealed class YtDlpMetadataService
{
    private static readonly TimeSpan VideoTimeout = TimeSpan.FromSeconds(90);
    private static readonly TimeSpan PlaylistTimeout = TimeSpan.FromSeconds(240);
    private readonly YtDlpClient _client;

    public YtDlpMetadataService(YtDlpClient client)
    {
        _client = client;
    }

    public async Task<MetadataResult<VideoMetadata>> GetVideoAsync(
        string url,
        ToolPaths tools,
        string? cookiesPath,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(tools.YtDlpPath))
        {
            return MetadataResult<VideoMetadata>.Fail(MissingYtDlp());
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(VideoTimeout);
        try
        {
            var result = await _client.GetVideoInfoAsync(tools, url, cookiesPath, timeout.Token).ConfigureAwait(false);
            if (result.ExitCode != 0)
            {
                var error = ErrorClassifier.Classify(Combine(result), result.ExitCode);
                AppLog.Warn($"Metadata failed for {url}: {error.Category} | {error.Title}");
                return MetadataResult<VideoMetadata>.Fail(error);
            }

            try
            {
                return MetadataResult<VideoMetadata>.Ok(YtDlpJson.ParseVideo(result.StandardOutput, url));
            }
            catch (Exception ex) when (ex is JsonException or FormatException or InvalidOperationException)
            {
                AppLog.Error("Could not parse yt-dlp video JSON.", ex);
                return MetadataResult<VideoMetadata>.Fail(UnreadableResponse());
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return MetadataResult<VideoMetadata>.Fail(TimeoutError());
        }
        catch (Win32Exception ex)
        {
            AppLog.Error("yt-dlp could not be started.", ex);
            return MetadataResult<VideoMetadata>.Fail(MissingYtDlp());
        }
    }

    public async Task<MetadataResult<PlaylistMetadata>> GetPlaylistAsync(
        string url,
        string playlistId,
        ToolPaths tools,
        string? cookiesPath,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(tools.YtDlpPath))
        {
            return MetadataResult<PlaylistMetadata>.Fail(MissingYtDlp());
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(PlaylistTimeout);
        try
        {
            var result = await _client.GetPlaylistInfoAsync(tools, url, cookiesPath, timeout.Token).ConfigureAwait(false);
            if (result.ExitCode != 0)
            {
                var error = ErrorClassifier.Classify(Combine(result), result.ExitCode);
                AppLog.Warn($"Playlist listing failed for {url}: {error.Category} | {error.Title}");
                return MetadataResult<PlaylistMetadata>.Fail(error);
            }

            try
            {
                return MetadataResult<PlaylistMetadata>.Ok(YtDlpJson.ParsePlaylist(result.StandardOutput, playlistId, url));
            }
            catch (Exception ex) when (ex is JsonException or FormatException or InvalidOperationException)
            {
                AppLog.Error("Could not parse yt-dlp playlist JSON.", ex);
                return MetadataResult<PlaylistMetadata>.Fail(UnreadableResponse());
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return MetadataResult<PlaylistMetadata>.Fail(TimeoutError());
        }
        catch (Win32Exception ex)
        {
            AppLog.Error("yt-dlp could not be started.", ex);
            return MetadataResult<PlaylistMetadata>.Fail(MissingYtDlp());
        }
    }

    private static string Combine(ProcessResult result) => result.StandardOutput + "\n" + result.StandardError;

    private static DownloadError MissingYtDlp() =>
        ErrorClassifier.MissingTool("yt-dlp", "Установите yt-dlp в разделе «Настройки → Инструменты» и повторите попытку.");

    private static DownloadError TimeoutError() =>
        new(ErrorCategory.Network, "YouTube не ответил вовремя", "Проверьте подключение к интернету и повторите попытку.");

    private static DownloadError UnreadableResponse() =>
        new(ErrorCategory.OutdatedTool, "Не удалось разобрать ответ YouTube", "Возможно, yt-dlp устарел. Обновите его в разделе «Настройки → Инструменты».");
}
