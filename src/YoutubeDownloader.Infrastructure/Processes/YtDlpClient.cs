using YoutubeDownloader.Core.Media;
using YoutubeDownloader.Core.Models;

namespace YoutubeDownloader.Infrastructure.Processes;

/// <summary>Thin process-level facade over yt-dlp. Argument construction lives in Core and is unit-tested.</summary>
public sealed class YtDlpClient
{
    private readonly ProcessRunner _runner;

    public YtDlpClient(ProcessRunner runner)
    {
        _runner = runner;
    }

    public Task<ProcessResult> GetVideoInfoAsync(ToolPaths tools, string url, string? cookiesPath, CancellationToken cancellationToken) =>
        _runner.RunAsync(tools.YtDlpPath!, WithPrefix(tools, YtDlpArguments.VideoInfo(url, cookiesPath)), null, cancellationToken, tools.YtDlpEnvironment);

    public Task<ProcessResult> GetPlaylistInfoAsync(ToolPaths tools, string url, string? cookiesPath, CancellationToken cancellationToken) =>
        _runner.RunAsync(tools.YtDlpPath!, WithPrefix(tools, YtDlpArguments.PlaylistInfo(url, cookiesPath)), null, cancellationToken, tools.YtDlpEnvironment);

    public Task<ProcessResult> DownloadAsync(ToolPaths tools, DownloadJob job, Action<string> onLine, CancellationToken cancellationToken) =>
        _runner.RunAsync(tools.YtDlpPath!, WithPrefix(tools, YtDlpArguments.Download(job)), onLine, cancellationToken, tools.YtDlpEnvironment);

    private static IEnumerable<string> WithPrefix(ToolPaths tools, IEnumerable<string> arguments) =>
        tools.YtDlpPrefixArgs is null ? arguments : tools.YtDlpPrefixArgs.Concat(arguments);
}
