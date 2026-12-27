using YoutubeDownloader.Core.Models;
using YoutubeDownloader.Core.Errors;
using YoutubeDownloader.Core.Parsing;
using YoutubeDownloader.Core.Platform;

namespace YoutubeDownloader.Tests;

public static class ChannelLinksTests
{
    [Fact]
    public static void ChannelUrl_ExpandsToVideosTab_AndRespectsExplicitTabs()
    {
        Assert.Equal("https://www.youtube.com/@SomeChannel/videos", ChannelLinks.GetVideosUrl("https://www.youtube.com/@SomeChannel"));
        Assert.Equal("https://www.youtube.com/@SomeChannel/videos", ChannelLinks.GetVideosUrl("https://www.youtube.com/@SomeChannel/"));
        Assert.Equal("https://www.youtube.com/channel/UC123/videos", ChannelLinks.GetVideosUrl("https://www.youtube.com/channel/UC123"));
        Assert.Equal("https://www.youtube.com/c/OldName/videos", ChannelLinks.GetVideosUrl("https://www.youtube.com/c/OldName/featured"));
        Assert.Equal("https://www.youtube.com/user/LegacyUser/videos", ChannelLinks.GetVideosUrl("https://www.youtube.com/user/LegacyUser/playlists"));
        Assert.Equal("https://www.youtube.com/@SomeChannel/videos", ChannelLinks.GetVideosUrl("https://www.youtube.com/@SomeChannel/videos"));
        Assert.Equal("https://www.youtube.com/@SomeChannel/shorts", ChannelLinks.GetVideosUrl("https://www.youtube.com/@SomeChannel/shorts"));
        Assert.Equal("https://www.youtube.com/@SomeChannel/streams", ChannelLinks.GetVideosUrl("https://www.youtube.com/@SomeChannel/streams"));
    }

    [Fact]
    public static void AutoPauseSettings_HaveSafeDefaultsAndAreClamped()
    {
        var defaults = new AppSettings();
        Assert.False(defaults.AutoPauseEnabled);
        Assert.Equal(2, defaults.AutoPauseEvery);
        Assert.Equal(180, defaults.AutoPauseSeconds);
        Assert.Equal("Neon", defaults.EqualizerStyle);
        Assert.Equal(Path.Combine(KnownFolders.GetDownloadsPath(), "YouTube Downloader"), AppSettings.GetDefaultFolder());
        Assert.True(RetryPolicy.IsAutoRetryable(ErrorCategory.Network));
        Assert.True(RetryPolicy.IsAutoRetryable(ErrorCategory.AuthenticationRequired));
        Assert.True(RetryPolicy.IsAutoRetryable(ErrorCategory.Unknown));
        Assert.False(RetryPolicy.IsAutoRetryable(ErrorCategory.Unavailable));
        Assert.False(RetryPolicy.IsAutoRetryable(ErrorCategory.Disk));
        Assert.False(RetryPolicy.IsAutoRetryable(ErrorCategory.MissingTool));

        var settings = new AppSettings { AutoPauseEvery = 0, AutoPauseSeconds = 1 };
        settings.Normalize();
        Assert.Equal(1, settings.AutoPauseEvery);
        Assert.Equal(10, settings.AutoPauseSeconds);

        settings.AutoPauseEvery = 999;
        settings.AutoPauseSeconds = 99999;
        settings.Normalize();
        Assert.Equal(20, settings.AutoPauseEvery);
        Assert.Equal(300, settings.AutoPauseSeconds);

    }
}
