using System.Globalization;
using System.Text.RegularExpressions;

namespace YoutubeDownloader.Core.Formatting;

public sealed record FileNamingContext(
    string Title,
    string Channel,
    string Id,
    string Quality,
    int? Index = null,
    DateTime? Date = null);

/// <summary>Pure filename logic: template expansion, Windows-safe sanitizing and collision-free names.</summary>
public static class FileNamingService
{
    public const string DefaultTemplate = "{title} [{id}]";
    public const int MaxBaseNameLength = 120;
    public const int MaxFolderNameLength = 80;

    private static readonly Regex TokenRegex = new(@"\{([A-Za-z0-9_]+)\}", RegexOptions.Compiled);
    private static readonly Regex InvalidCharsRegex = new(@"[<>:""/\\|?*\x00-\x1F]", RegexOptions.Compiled);
    private static readonly Regex WhitespaceRegex = new(@"\s+", RegexOptions.Compiled);
    private static readonly Regex DotRunRegex = new(@"\.{2,}", RegexOptions.Compiled);

    private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    public static string BuildBaseName(string? template, FileNamingContext context)
    {
        var effective = string.IsNullOrWhiteSpace(template) ? DefaultTemplate : template.Trim();
        var expanded = TokenRegex.Replace(effective, match =>
        {
            var token = match.Groups[1].Value.ToLowerInvariant();
            return token switch
            {
                "title" => context.Title ?? "",
                "channel" => context.Channel ?? "",
                "id" => context.Id ?? "",
                "quality" => context.Quality ?? "",
                "index" => context.Index is null
                    ? ""
                    : context.Index.Value < 100 ? context.Index.Value.ToString("D2", CultureInfo.InvariantCulture) : context.Index.Value.ToString(CultureInfo.InvariantCulture),
                "date" => (context.Date ?? DateTime.Now).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                _ => match.Value,
            };
        });

        return Sanitize(expanded, MaxBaseNameLength, "video");
    }

    public static string SanitizeFolderName(string? folderName) =>
        Sanitize(folderName ?? "", MaxFolderNameLength, "Плейлист");

    /// <summary>Returns a base name (without extension) that does not clash with existing files or reserved names.</summary>
    public static string EnsureUniqueBaseName(
        string directory,
        string baseName,
        string extension,
        ISet<string>? reservedBaseNames = null)
    {
        baseName = Sanitize(baseName, MaxBaseNameLength, "video");
        for (var n = 0; n < 10000; n++)
        {
            var candidate = n == 0 ? baseName : $"{baseName} ({n})";
            if (reservedBaseNames?.Contains(candidate) == true)
            {
                continue;
            }

            var path = Path.Combine(directory, candidate);
            if (File.Exists(path + extension) ||
                File.Exists(path + extension + ".part") ||
                File.Exists(path + extension + ".ytdl"))
            {
                continue;
            }

            reservedBaseNames?.Add(candidate);
            return candidate;
        }

        var fallback = $"{baseName} {Guid.NewGuid():N}"[..Math.Min(MaxBaseNameLength, baseName.Length + 9)];
        reservedBaseNames?.Add(fallback);
        return fallback;
    }

    /// <summary>yt-dlp treats % as the start of its own output-template field, so literal percents must be doubled.</summary>
    public static string EscapeYtDlpTemplate(string value) => value.Replace("%", "%%");

    public static string Sanitize(string? value, int maxLength, string fallback)
    {
        var text = InvalidCharsRegex.Replace(value ?? string.Empty, " ");
        text = DotRunRegex.Replace(text, ".");
        text = WhitespaceRegex.Replace(text, " ").Trim().TrimEnd('.', ' ');
        if (text.Length == 0)
        {
            return fallback;
        }

        if (text.Length > maxLength)
        {
            text = text[..maxLength].TrimEnd(' ', '.');
            if (text.Length == 0)
            {
                return fallback;
            }
        }

        var stem = text.Split('.')[0].TrimEnd(' ');
        if (ReservedNames.Contains(stem))
        {
            text = "_" + text;
        }

        return text;
    }
}
