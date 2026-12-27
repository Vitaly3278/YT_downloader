using System.Globalization;

namespace YoutubeDownloader.Core.Progress;

public sealed record DownloadProgress(
    string Status,
    long? DownloadedBytes,
    long? TotalBytes,
    double? SpeedBytesPerSecond,
    double? EtaSeconds,
    double? Percent);

/// <summary>Parses the custom progress and final-path lines emitted by yt-dlp.</summary>
public static class ProgressParser
{
    public const string ProgressMarker = "PROGRESS|";
    public const string FinalFileMarker = "FINALFILE|";

    public static bool TryParse(string? line, out DownloadProgress progress)
    {
        progress = null!;
        if (string.IsNullOrEmpty(line))
        {
            return false;
        }

        var marker = line.IndexOf(ProgressMarker, StringComparison.Ordinal);
        if (marker < 0)
        {
            return false;
        }

        var fields = line[(marker + ProgressMarker.Length)..].Split('|');
        if (fields.Length < 6)
        {
            return false;
        }

        var status = fields[0].Trim();
        if (status.Length == 0 || status.Equals("NA", StringComparison.OrdinalIgnoreCase))
        {
            status = "downloading";
        }

        var downloaded = ToLong(fields[1]);
        var total = ToLong(fields[2]);
        var speed = ToDouble(fields[3]);
        var eta = ToDouble(fields[4]);
        var percent = ToPercent(fields[5]);

        if (status.Equals("finished", StringComparison.OrdinalIgnoreCase))
        {
            percent = 100;
        }
        else if (percent is null && downloaded is not null && total is > 0)
        {
            percent = downloaded.Value * 100.0 / total.Value;
        }

        if (percent is not null)
        {
            percent = Math.Clamp(percent.Value, 0, 100);
        }

        progress = new DownloadProgress(status, downloaded, total, speed, eta, percent);
        return true;
    }

    public static string? TryParseFinalFile(string? line)
    {
        if (string.IsNullOrEmpty(line))
        {
            return null;
        }

        var marker = line.IndexOf(FinalFileMarker, StringComparison.Ordinal);
        if (marker < 0)
        {
            return null;
        }

        var path = line[(marker + FinalFileMarker.Length)..].Trim().Trim('"');
        return path.Length == 0 ? null : path;
    }

    private static double? ToDouble(string value)
    {
        var text = value.Trim();
        if (text.Length == 0 || text.Equals("NA", StringComparison.OrdinalIgnoreCase) || text.Equals("None", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var result) &&
               !double.IsNaN(result) && !double.IsInfinity(result)
            ? result
            : null;
    }

    private static long? ToLong(string value)
    {
        var number = ToDouble(value);
        return number is null ? null : (long)Math.Round(number.Value);
    }

    private static double? ToPercent(string value)
    {
        var text = value.Trim().Replace("%", string.Empty).Trim();
        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var result) &&
               !double.IsNaN(result) && !double.IsInfinity(result)
            ? result
            : null;
    }
}

