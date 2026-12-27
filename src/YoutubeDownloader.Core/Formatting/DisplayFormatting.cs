using System.Globalization;
using YoutubeDownloader.Core.Models;

namespace YoutubeDownloader.Core.Formatting;

/// <summary>Human-friendly Russian formatting shared by the preview, queue, history and tests.</summary>
public static class DisplayFormatting
{
    private static readonly CultureInfo Ru = CultureInfo.GetCultureInfo("ru-RU");

    public static string FormatName(DownloadFormat format) => format == DownloadFormat.Mp3 ? "MP3" : "MP4";

    public static int? ToHeight(this VideoQuality quality) => quality switch
    {
        VideoQuality.P2160 => 2160,
        VideoQuality.P1440 => 1440,
        VideoQuality.P1080 => 1080,
        VideoQuality.P720 => 720,
        VideoQuality.P480 => 480,
        VideoQuality.P360 => 360,
        _ => null,
    };

    /// <summary>Short quality label for badges and summaries.</summary>
    public static string QualityShort(DownloadFormat format, VideoQuality quality, int mp3BitrateKbps)
    {
        if (format == DownloadFormat.Mp3)
        {
            return $"{mp3BitrateKbps} кбит/с";
        }

        return quality switch
        {
            VideoQuality.Best => "Лучшее",
            VideoQuality.P2160 => "2160p",
            VideoQuality.P1440 => "1440p",
            VideoQuality.P1080 => "1080p",
            VideoQuality.P720 => "720p",
            VideoQuality.P480 => "480p",
            VideoQuality.P360 => "360p",
            _ => "Лучшее",
        };
    }

    public static string BadgeLabel(DownloadFormat format, VideoQuality quality, int mp3BitrateKbps) =>
        $"{FormatName(format)} · {QualityShort(format, quality, mp3BitrateKbps)}";

    public static string FormatDurationClock(double seconds)
    {
        if (double.IsNaN(seconds) || double.IsInfinity(seconds) || seconds < 0)
        {
            return "—";
        }

        var total = (long)Math.Round(seconds);
        var hours = total / 3600;
        var minutes = total % 3600 / 60;
        var secs = total % 60;
        return hours > 0 ? $"{hours}:{minutes:00}:{secs:00}" : $"{minutes}:{secs:00}";
    }

    public static string FormatDurationEstimate(double seconds)
    {
        if (seconds <= 0)
        {
            return "";
        }

        if (seconds < 60)
        {
            return $"≈ {Math.Ceiling(seconds):0} с";
        }

        var span = TimeSpan.FromSeconds(seconds);
        return span.TotalHours >= 1
            ? $"≈ {(int)span.TotalHours} ч {span.Minutes:00} мин"
            : $"≈ {Math.Max(1, (int)Math.Round(span.TotalMinutes))} мин";
    }

    public static string FormatBytes(double bytes)
    {
        if (double.IsNaN(bytes) || double.IsInfinity(bytes) || bytes < 0)
        {
            return "—";
        }

        string[] units = { "Б", "КБ", "МБ", "ГБ", "ТБ" };
        var value = bytes;
        var index = 0;
        while (value >= 1024 && index < units.Length - 1)
        {
            value /= 1024;
            index++;
        }

        var format = index == 0 ? "0" : value >= 100 ? "0" : "0.0";
        return $"{value.ToString(format, Ru)} {units[index]}";
    }

    public static string FormatSpeed(double? bytesPerSecond) =>
        bytesPerSecond is null or <= 0 ? "—" : FormatBytes(bytesPerSecond.Value) + "/с";

    public static string FormatEta(double? seconds)
    {
        if (seconds is null or <= 0 || double.IsNaN(seconds.Value) || double.IsInfinity(seconds.Value))
        {
            return "—";
        }

        if (seconds < 60)
        {
            return $"~{Math.Ceiling(seconds.Value):0} с";
        }

        if (seconds < 3600)
        {
            return $"~{Math.Ceiling(seconds.Value / 60):0} мин";
        }

        return $"~{(int)(seconds.Value / 3600)} ч {(int)(seconds.Value % 3600 / 60):00} мин";
    }

    /// <summary>Rough download-size estimate: bitrate of the chosen format multiplied by duration.</summary>
    public static long EstimateSizeBytes(DownloadFormat format, VideoQuality quality, int mp3BitrateKbps, double durationSeconds)
    {
        if (durationSeconds <= 0 || double.IsNaN(durationSeconds))
        {
            return 0;
        }

        double kbps;
        if (format == DownloadFormat.Mp3)
        {
            var bitrate = AppSettings.ValidMp3Bitrates.Contains(mp3BitrateKbps) ? mp3BitrateKbps : 320;
            kbps = bitrate * 1.03;
        }
        else
        {
            kbps = quality switch
            {
                VideoQuality.Best => 9000,
                VideoQuality.P2160 => 12000,
                VideoQuality.P1440 => 8000,
                VideoQuality.P1080 => 4500,
                VideoQuality.P720 => 2500,
                VideoQuality.P480 => 1200,
                VideoQuality.P360 => 700,
                _ => 4500,
            };
        }

        return (long)(durationSeconds * kbps * 1000 / 8);
    }

    public static string FormatCount(int count, string one, string few, string many)
    {
        var mod100 = Math.Abs(count) % 100;
        var mod10 = mod100 % 10;
        string word;
        if (mod100 is >= 11 and <= 14)
        {
            word = many;
        }
        else
        {
            word = mod10 switch
            {
                1 => one,
                2 or 3 or 4 => few,
                _ => many,
            };
        }

        return $"{count} {word}";
    }
}

