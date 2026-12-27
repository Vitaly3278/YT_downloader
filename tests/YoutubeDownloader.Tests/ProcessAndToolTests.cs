using System.Diagnostics;
using YoutubeDownloader.Core.Models;
using YoutubeDownloader.Infrastructure;
using YoutubeDownloader.Infrastructure.Processes;
using YoutubeDownloader.Infrastructure.Tools;

namespace YoutubeDownloader.Tests;

public static class ProcessAndToolTests
{
    [Fact]
    public static async Task ProcessRunner_CapturesBothStreamsAndExitCode()
    {
        var runner = new ProcessRunner();
        var result = await runner.RunAsync(
            "cmd.exe",
            new[] { "/d", "/c", "echo hello-from-stdout & echo oops-from-stderr 1>&2 & exit /b 7" },
            null,
            CancellationToken.None);
        Assert.Equal(7, result.ExitCode);
        Assert.Contains("hello-from-stdout", result.StandardOutput);
        Assert.Contains("oops-from-stderr", result.StandardError);
    }

    [Fact]
    public static async Task ProcessRunner_StreamsLinesToCallback()
    {
        var runner = new ProcessRunner();
        var lines = new List<string>();
        var result = await runner.RunAsync(
            "cmd.exe",
            new[] { "/d", "/c", "echo first & echo second" },
            lines.Add,
            CancellationToken.None);
        Assert.Equal(0, result.ExitCode);
        Assert.True(lines.Any(l => l.Contains("first")));
        Assert.True(lines.Any(l => l.Contains("second")));
    }

    [Fact]
    public static async Task ProcessRunner_CancellationKillsProcessAndThrows()
    {
        var runner = new ProcessRunner();
        using var cts = new CancellationTokenSource(250);
        var stopwatch = Stopwatch.StartNew();
        var canceled = false;
        try
        {
            await runner.RunAsync("ping.exe", new[] { "-n", "30", "127.0.0.1" }, null, cts.Token);
        }
        catch (OperationCanceledException)
        {
            canceled = true;
        }

        Assert.True(canceled, "Cancellation must surface as OperationCanceledException.");
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(8), "Process tree should be killed quickly.");
    }

    [Fact]
    public static void ToolsService_ResolvesToolsNextToDataAndHonoursConfiguredPaths()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ytd-tools-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var paths = new AppPaths(dir);
            paths.EnsureToolsDirectory();
            var ytDlp = Path.Combine(paths.ToolsDirectory, "yt-dlp.exe");
            var ffmpeg = Path.Combine(paths.ToolsDirectory, "ffmpeg.exe");
            File.WriteAllText(ytDlp, "stub");
            File.WriteAllText(ffmpeg, "stub");
            var service = new ToolsService(paths, new ProcessRunner());
            var resolved = service.Resolve("", "");
            Assert.Equal(Path.GetFullPath(ytDlp), resolved.YtDlpPath);
            Assert.Equal(Path.GetFullPath(ffmpeg), resolved.FfmpegPath);
            Assert.True(resolved.HasYtDlp && resolved.HasFfmpeg);

            var explicitDir = Path.Combine(dir, "custom");
            Directory.CreateDirectory(explicitDir);
            var explicitYtDlp = Path.Combine(explicitDir, "my-yt-dlp.exe");
            File.WriteAllText(explicitYtDlp, "stub");
            var overridden = service.Resolve(explicitYtDlp, Path.Combine(dir, "missing-ffmpeg.exe"));
            Assert.Equal(Path.GetFullPath(explicitYtDlp), overridden.YtDlpPath);
            Assert.Equal(Path.GetFullPath(ffmpeg), overridden.FfmpegPath);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public static async Task MetadataService_WithoutYtDlp_ReturnsFriendlyMissingToolError()
    {
        var service = new YtDlpMetadataService(new YtDlpClient(new ProcessRunner()));
        var result = await service.GetVideoAsync("https://youtu.be/dQw4w9WgXcQ", new ToolPaths(null, null), null);
        Assert.False(result.Success);
        Assert.Equal(ErrorCategory.MissingTool, result.Error?.Category);
        Assert.Contains("yt-dlp", result.Error?.Message ?? "");

        var playlist = await service.GetPlaylistAsync("https://www.youtube.com/playlist?list=PL1", "PL1", new ToolPaths(null, null), null);
        Assert.False(playlist.Success);
        Assert.Equal(ErrorCategory.MissingTool, playlist.Error?.Category);
    }
}

