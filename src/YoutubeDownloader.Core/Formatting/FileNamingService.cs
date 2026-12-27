using System.Globalization;
using System.Text;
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
    public const int MaxMp3BaseNameLength = 30;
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
        var isMp3 = string.Equals(extension, ".mp3", StringComparison.OrdinalIgnoreCase);
        var maxLength = isMp3 ? MaxMp3BaseNameLength : MaxBaseNameLength;
        baseName = isMp3 ? SanitizeMp3BaseName(baseName) : Sanitize(baseName, maxLength, "video");
        for (var n = 0; n < 10000; n++)
        {
            string candidate;
            if (n == 0)
            {
                candidate = baseName;
            }
            else
            {
                // MP3 names use only readable text: a space and a number, no parentheses.
                var suffix = isMp3 ? $" {n}" : $" ({n})";
                var available = Math.Max(1, maxLength - suffix.Length);
                var stem = baseName.Length > available ? baseName[..available].TrimEnd(' ', '.') : baseName;
                candidate = (stem.Length == 0 ? (isMp3 ? "Трек" : "video") : stem) + suffix;
            }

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

        var fallback = $"{baseName} {Guid.NewGuid():N}"[..Math.Min(maxLength, baseName.Length + 9)];
        reservedBaseNames?.Add(fallback);
        return fallback;
    }

    /// <summary>
    /// MP3 file name (without extension): "Исполнитель - Название".
    /// Emoji and punctuation are removed; only letters, digits, spaces and the separating hyphen remain.
    /// If yt-dlp did not provide an artist, a leading "Artist - Song" title is split; otherwise the channel is used.
    /// </summary>
    public static string BuildMp3BaseName(string? artist, string? title, string? fallbackArtist = null)
    {
        var rawTitle = title ?? "";
        var rawArtist = artist ?? "";
        if (string.IsNullOrWhiteSpace(rawArtist))
        {
            var split = SplitArtistTitle(rawTitle);
            if (split is not null)
            {
                rawArtist = split.Value.Artist;
                rawTitle = split.Value.Title;
            }
        }
        else
        {
            var trimmedArtist = rawArtist.Trim();
            foreach (var separator in new[] { " - ", " – ", " — " })
            {
                var prefix = trimmedArtist + separator;
                if (rawTitle.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    rawTitle = rawTitle[prefix.Length..];
                    break;
                }
            }
        }

        var cleanArtist = CleanMp3Part(rawArtist);
        if (cleanArtist.Length == 0)
        {
            cleanArtist = CleanMp3Part(fallbackArtist);
        }

        var cleanTitle = CleanMp3Part(rawTitle);
        if (cleanArtist.Length == 0)
        {
            cleanArtist = "Неизвестно";
        }

        if (cleanTitle.Length == 0)
        {
            cleanTitle = "Трек";
        }

        // Leave room for the song title even when the artist name is long.
        if (cleanArtist.Length > 18)
        {
            cleanArtist = TruncateAtWord(cleanArtist, 18);
        }

        var titleBudget = Math.Max(1, MaxMp3BaseNameLength - 3 - cleanArtist.Length);
        if (cleanTitle.Length > titleBudget)
        {
            cleanTitle = TruncateAtWord(cleanTitle, titleBudget);
        }

        var result = $"{cleanArtist} - {cleanTitle}".TrimEnd(' ', '-');
        if (result.Length > MaxMp3BaseNameLength)
        {
            result = result[..MaxMp3BaseNameLength].TrimEnd(' ', '-');
        }

        return result.Length == 0 ? "Трек" : result;
    }

    /// <summary>Fallback sanitizer for MP3 base names coming from history or an older queue snapshot.</summary>
    public static string SanitizeMp3BaseName(string? value)
    {
        var raw = (value ?? "").Trim();
        var split = SplitArtistTitle(raw);
        if (split is not null)
        {
            return BuildMp3BaseName(split.Value.Artist, split.Value.Title);
        }

        var clean = CleanMp3Part(raw);
        if (clean.Length == 0)
        {
            return "Трек";
        }

        return clean.Length > MaxMp3BaseNameLength ? TruncateAtWord(clean, MaxMp3BaseNameLength) : clean;
    }

    private static (string Artist, string Title)? SplitArtistTitle(string? rawTitle)
    {
        if (string.IsNullOrWhiteSpace(rawTitle))
        {
            return null;
        }

        var trimmed = rawTitle.Trim();
        foreach (var separator in new[] { " - ", " – ", " — ", " –", " —", "–", "—" })
        {
            var index = trimmed.IndexOf(separator, StringComparison.Ordinal);
            if (index > 0 && index + separator.Length < trimmed.Length)
            {
                var artist = trimmed[..index].Trim();
                var title = trimmed[(index + separator.Length)..].Trim();
                if (artist.Length > 0 && title.Length > 0)
                {
                    return (artist, title);
                }
            }
        }

        return null;
    }

    private static string CleanMp3Part(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "";
        }

        string normalized;
        try
        {
            normalized = value.Normalize(NormalizationForm.FormC);
        }
        catch
        {
            normalized = value;
        }

        var builder = new StringBuilder(normalized.Length);
        foreach (var ch in normalized)
        {
            // Keep readable text: Unicode letters and digits. Everything else (emoji, punctuation, symbols) becomes a space.
            builder.Append(char.IsLetterOrDigit(ch) ? ch : ' ');
        }

        return WhitespaceRegex.Replace(builder.ToString(), " ").Trim(' ', '-', '.');
    }

    private static string TruncateAtWord(string value, int budget)
    {
        if (budget <= 0)
        {
            return "";
        }

        if (value.Length <= budget)
        {
            return value;
        }

        var slice = value[..budget];
        var lastSpace = slice.LastIndexOf(' ');
        if (lastSpace >= Math.Max(1, budget / 2))
        {
            slice = slice[..lastSpace];
        }

        var result = slice.TrimEnd(' ', '-', '.');
        return result.Length == 0 ? value[..budget].TrimEnd(' ', '-', '.') : result;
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
