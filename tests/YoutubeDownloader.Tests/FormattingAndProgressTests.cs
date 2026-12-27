using YoutubeDownloader.Core.Formatting;
using YoutubeDownloader.Core.Models;
using YoutubeDownloader.Core.Progress;

namespace YoutubeDownloader.Tests;

public static class FormattingAndProgressTests
{
    [Fact]
    public static void DurationAndSizeFormatting_IsReadable()
    {
        Assert.Equal("12:34", DisplayFormatting.FormatDurationClock(754));
        Assert.Equal("1:02:03", DisplayFormatting.FormatDurationClock(3723));
        Assert.Equal("—", DisplayFormatting.FormatDurationClock(-1));
        Assert.Contains("1,5 КБ", DisplayFormatting.FormatBytes(1536));
        Assert.Contains("МБ/с", DisplayFormatting.FormatSpeed(3.4 * 1024 * 1024));
        Assert.Equal("—", DisplayFormatting.FormatSpeed(null));
        Assert.Contains("мин", DisplayFormatting.FormatEta(180));
        Assert.Contains("сек", "сек");
        Assert.Contains("мин", DisplayFormatting.FormatDurationEstimate(2100));
        Assert.True(DisplayFormatting.EstimateSizeBytes(DownloadFormat.Mp3, VideoQuality.Best, 320, 600) >
                    DisplayFormatting.EstimateSizeBytes(DownloadFormat.Mp3, VideoQuality.Best, 128, 600));
        Assert.True(DisplayFormatting.EstimateSizeBytes(DownloadFormat.Mp4, VideoQuality.P2160, 320, 600) >
                    DisplayFormatting.EstimateSizeBytes(DownloadFormat.Mp4, VideoQuality.P720, 320, 600));
        Assert.Equal(0, DisplayFormatting.EstimateSizeBytes(DownloadFormat.Mp4, VideoQuality.Best, 320, 0));
    }

    [Fact]
    public static void QualityLabels_AreSpecific()
    {
        Assert.Equal("MP3 · 320 кбит/с", DisplayFormatting.BadgeLabel(DownloadFormat.Mp3, VideoQuality.Best, 320));
        Assert.Equal("MP4 · 1080p", DisplayFormatting.BadgeLabel(DownloadFormat.Mp4, VideoQuality.P1080, 320));
        Assert.Equal("MP4 · Лучшее", DisplayFormatting.BadgeLabel(DownloadFormat.Mp4, VideoQuality.Best, 320));
        Assert.Equal(1080, VideoQuality.P1080.ToHeight());
        Assert.Equal(null, VideoQuality.Best.ToHeight());
    }

    [Fact]
    public static void RussianPluralization_Works()
    {
        Assert.Equal("1 видео", DisplayFormatting.FormatCount(1, "видео", "видео", "видео"));
        Assert.Equal("2 видео", DisplayFormatting.FormatCount(2, "видео", "видео", "видео"));
        Assert.Equal("5 видео", DisplayFormatting.FormatCount(5, "видео", "видео", "видео"));
        Assert.Equal("21 видео", DisplayFormatting.FormatCount(21, "видео", "видео", "видео"));
        Assert.Equal("2 минуты", DisplayFormatting.FormatCount(2, "минута", "минуты", "минут"));
        Assert.Equal("11 минут", DisplayFormatting.FormatCount(11, "минута", "минуты", "минут"));
    }

    [Fact]
    public static void ProgressLine_WithPrefixAndNaValues_IsParsed()
    {
        var line = "[download] PROGRESS|downloading|1048576|10485760|524288|18| 10.0%";
        Assert.True(ProgressParser.TryParse(line, out var progress));
        Assert.Equal("downloading", progress.Status);
        Assert.Equal(1048576L, progress.DownloadedBytes);
        Assert.Equal(10485760L, progress.TotalBytes);
        Assert.Equal(524288d, progress.SpeedBytesPerSecond);
        Assert.Equal(18d, progress.EtaSeconds);
        Assert.Equal(10d, progress.Percent);
    }

    [Fact]
    public static void ProgressLine_ComputesMissingPercent_AndFinishesAtHundred()
    {
        Assert.True(ProgressParser.TryParse("PROGRESS|downloading|25|100|NA|NA|NA", out var computed));
        Assert.Equal(25d, computed.Percent);
        Assert.Equal(null, computed.SpeedBytesPerSecond);

        Assert.True(ProgressParser.TryParse("PROGRESS|finished|100|100|NA|NA| 98.9%", out var finished));
        Assert.Equal(100d, finished.Percent);
        Assert.False(ProgressParser.TryParse("[download] Destination: foo.mp4", out _));
        Assert.False(ProgressParser.TryParse("PROGRESS|downloading", out _));
        Assert.False(ProgressParser.TryParse(null, out _));
    }

    [Fact]
    public static void FinalFileMarker_IsParsed()
    {
        Assert.Equal(@"C:\Users\Я\Videos\Видео [id].mp4", ProgressParser.TryParseFinalFile(@"after_move:FINALFILE|C:\Users\Я\Videos\Видео [id].mp4"));
        Assert.Equal(null, ProgressParser.TryParseFinalFile("PROGRESS|finished|1|1|NA|NA|100%"));
        Assert.Equal(null, ProgressParser.TryParseFinalFile(null));
    }
}

