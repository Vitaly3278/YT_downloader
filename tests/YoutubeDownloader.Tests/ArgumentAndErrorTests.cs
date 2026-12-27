using YoutubeDownloader.Core.Errors;
using YoutubeDownloader.Core.Media;
using YoutubeDownloader.Core.Models;
using YoutubeDownloader.Core.Progress;

namespace YoutubeDownloader.Tests;

public static class ArgumentAndErrorTests
{
    private static DownloadJob Job(DownloadFormat format, VideoQuality quality = VideoQuality.P1080, string baseName = "100% Video", string? cookies = null, string? ffmpeg = @"C:\tools\ffmpeg.exe")
    {
        return new DownloadJob(
            "https://www.youtube.com/watch?v=dQw4w9WgXcQ",
            format,
            quality,
            320,
            CodecPreference.Compatible,
            @"C:\Videos\Test Folder",
            baseName,
            EmbedThumbnail: true,
            EmbedMetadata: true,
            FfmpegLocation: ffmpeg,
            CookiesPath: cookies);
    }

    [Fact]
    public static void VideoInfo_ArgumentsAreSafeAndComplete()
    {
        var args = YtDlpArguments.VideoInfo("https://www.youtube.com/watch?v=dQw4w9WgXcQ", @"C:\secret\cookies.txt");
        Assert.Contains("--dump-single-json", args);
        Assert.Contains("--no-playlist", args);
        Assert.Contains("--ignore-config", args);
        Assert.Equal("https://www.youtube.com/watch?v=dQw4w9WgXcQ", args[^1]);
        Assert.Contains("--cookies", args);
        Assert.Contains(@"C:\secret\cookies.txt", args);
        Assert.NotContains("--flat-playlist", args);
        var playlistArgs = YtDlpArguments.PlaylistInfo("https://www.youtube.com/playlist?list=PL1");
        Assert.Contains("--flat-playlist", playlistArgs);
        Assert.NotContains("--cookies", playlistArgs);
    }

    [Fact]
    public static void Mp3_ArgumentsContainExtractionBitrateEmbeddingAndOutput()
    {
        var args = YtDlpArguments.Download(Job(DownloadFormat.Mp3)).ToList();
        Assert.Contains("-x", args);
        Assert.Contains("mp3", args);
        Assert.Equal("320K", args[args.IndexOf("--audio-quality") + 1]);
        Assert.Contains("--embed-thumbnail", args);
        Assert.Contains("--embed-metadata", args);
        Assert.Contains("--ffmpeg-location", args);
        Assert.Equal(@"C:\Videos\Test Folder", args[args.IndexOf("-P") + 1]);
        Assert.Equal("100%% Video.%(ext)s", args[args.IndexOf("-o") + 1]);
        Assert.Equal("after_move:" + ProgressParser.FinalFileMarker + "%(filepath)s", args[args.IndexOf("--print") + 1]);
        Assert.Contains(YtDlpArguments.ProgressTemplate, args);
        Assert.Equal("https://www.youtube.com/watch?v=dQw4w9WgXcQ", args[^1]);
        Assert.DoesNotContain("--cookies", args);
    }

    [Fact]
    public static void Mp4_ArgumentsUseHeightLimitedCompatibleSelector()
    {
        var args = YtDlpArguments.Download(Job(DownloadFormat.Mp4)).ToList();
        var selector = args[args.IndexOf("-f") + 1];
        Assert.Contains("avc1", selector);
        Assert.Contains("height<=1080", selector);
        Assert.Contains("--merge-output-format", args);
        Assert.Contains("--remux-video", args);
        Assert.DoesNotContain("-x", args);
        Assert.Contains("--embed-thumbnail", args);

        var max = YtDlpArguments.FormatSelector(DownloadFormat.Mp4, VideoQuality.Best, CodecPreference.MaxQuality);
        Assert.Equal("bv*+ba/b", max);
        Assert.Contains("height<=720", YtDlpArguments.FormatSelector(DownloadFormat.Mp4, VideoQuality.P720, CodecPreference.Compatible));
        Assert.Equal("ba/b", YtDlpArguments.FormatSelector(DownloadFormat.Mp3, VideoQuality.P1080, CodecPreference.Compatible));
    }

    [Fact]
    public static void OptionalArguments_AreOmittedWhenNotRequested()
    {
        var job = Job(DownloadFormat.Mp4) with { EmbedThumbnail = false, EmbedMetadata = false, FfmpegLocation = null, CookiesPath = @"C:\cookies.txt" };
        var args = YtDlpArguments.Download(job);
        Assert.DoesNotContain("--embed-thumbnail", args);
        Assert.DoesNotContain("--embed-metadata", args);
        Assert.DoesNotContain("--ffmpeg-location", args);
        Assert.Contains("--cookies", args);
    }

    [Fact]
    public static void OptionalInfoCookies_AreIncluded()
    {
        var args = YtDlpArguments.VideoInfo("https://youtu.be/dQw4w9WgXcQ", @"D:\cookies.txt");
        Assert.Contains("--cookies", args);
        Assert.Contains(@"D:\cookies.txt", args);
    }

    [Fact]
    public static void ErrorClassifier_MapsCommonFailures()
    {
        var privateError = ErrorClassifier.Classify("ERROR: Private video. Sign in if you've been granted access", 1);
        Assert.Equal(ErrorCategory.Unavailable, privateError.Category);
        Assert.Contains("приватное", privateError.Title);

        var age = ErrorClassifier.Classify("Sign in to confirm your age. This video may be inappropriate for some users.", 1);
        Assert.Equal(ErrorCategory.AgeRestricted, age.Category);
        Assert.Contains("cookies", age.Message);

        var region = ErrorClassifier.Classify("ERROR: Video unavailable. This video is not available in your country", 1);
        Assert.Equal(ErrorCategory.RegionBlocked, region.Category);

        var bot = ErrorClassifier.Classify("Sign in to confirm you're not a bot. Use --cookies-from-browser", 1);
        Assert.Equal(ErrorCategory.AuthenticationRequired, bot.Category);

        var rate = ErrorClassifier.Classify("ERROR: HTTP Error 429: Too Many Requests", 1);
        Assert.Equal(ErrorCategory.Network, rate.Category);
        Assert.Contains("429", rate.Message);

        var missing = ErrorClassifier.Classify("ERROR: ffmpeg is not installed. Please install it", 1);
        Assert.Equal(ErrorCategory.MissingTool, missing.Category);

        var format = ErrorClassifier.Classify("ERROR: Requested format is not available", 1);
        Assert.Equal(ErrorCategory.FormatUnavailable, format.Category);

        var outdated = ErrorClassifier.Classify("ERROR: Unable to extract player_response; please report this issue", 1);
        Assert.Equal(ErrorCategory.OutdatedTool, outdated.Category);

        var disk = ErrorClassifier.Classify("OSError: [Errno 28] No space left on device", 1);
        Assert.Equal(ErrorCategory.Disk, disk.Category);

        var network = ErrorClassifier.Classify("ERROR: Unable to download webpage: The read operation timed out", 1);
        Assert.Equal(ErrorCategory.Network, network.Category);

        var unknown = ErrorClassifier.Classify("Something odd happened", 1);
        Assert.Equal(ErrorCategory.Unknown, unknown.Category);

        var none = ErrorClassifier.Classify("", 0);
        Assert.Equal(ErrorCategory.None, none.Category);
    }

    [Fact]
    public static void ErrorClassifier_KeepsShortTechnicalTail()
    {
        var error = ErrorClassifier.Classify(string.Join('\n', Enumerable.Range(0, 40).Select(i => "line " + i)), 1);
        Assert.True(error.Technical is not null && error.Technical.Contains("line 39") && error.Technical.Length < 1900);
        Assert.False(error.Technical!.Contains("line 0\n"));
    }

    [Fact]
    public static void ErrorClassifier_RecognizesVpnOffAndUnavailableVideoMessages()
    {
        var api = ErrorClassifier.Classify(
            "ERROR: [youtube] dQw4w9WgXcQ: Unable to download API page: [WinError 10054] An existing connection was forcibly closed by the remote host",
            1);
        Assert.Equal(ErrorCategory.Network, api.Category);
        Assert.Contains("подключением", api.Title);

        var unavailable = ErrorClassifier.Classify("ERROR: [youtube] bmOmLpkEwwM: This video is unavailable", 1);
        Assert.Equal(ErrorCategory.Unavailable, unavailable.Category);
        Assert.Contains("недоступно", unavailable.Title);

        var localized = ErrorClassifier.Classify(
            "ERROR: [youtube] x: Unable to download API page: [WinError 10054] Удаленный хост принудительно разорвал существующее подключение",
            1);
        Assert.Equal(ErrorCategory.Network, localized.Category);
    }

    [Fact]
    public static void ErrorClassifier_UnknownShowsLastTechnicalLineInMessage()
    {
        var error = ErrorClassifier.Classify("Traceback (most recent call last):\n  File x\nERROR: Something completely new happened", 1);
        Assert.Equal(ErrorCategory.Unknown, error.Category);
        Assert.Contains("Something completely new happened", error.Message);
    }
}
