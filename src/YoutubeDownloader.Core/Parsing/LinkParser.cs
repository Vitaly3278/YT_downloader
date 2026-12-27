using System.Text.RegularExpressions;
using YoutubeDownloader.Core.Models;

namespace YoutubeDownloader.Core.Parsing;

/// <summary>
/// Turns a blob of pasted text into classified YouTube links. No network access happens here.
/// </summary>
public static class LinkParser
{
    private static readonly Regex SchemeRegex = new("^[a-zA-Z][a-zA-Z0-9+.-]*://", RegexOptions.Compiled);
    private static readonly Regex VideoIdRegex = new("^[A-Za-z0-9_-]{11}$", RegexOptions.Compiled);
    private static readonly Regex PlaylistIdRegex = new("^[A-Za-z0-9_-]{2,}$", RegexOptions.Compiled);
    private static readonly Regex SpacesRegex = new(@"\s+", RegexOptions.Compiled);

    private static readonly HashSet<string> AllowedHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "youtube.com", "www.youtube.com", "m.youtube.com", "music.youtube.com",
        "youtu.be", "www.youtu.be", "youtube-nocookie.com", "www.youtube-nocookie.com",
    };

    private static readonly char[] LeadingTrimChars = { '(', '[', '{', '<', '«', '“', '”', '"', '\'' };
    private static readonly char[] TrailingTrimChars = { '.', ',', ';', ':', '!', '?', ')', ']', '}', '>', '»', '“', '”', '"', '\'' };

    /// <summary>Splits input by any whitespace, cleans wrapper punctuation and classifies every token.</summary>
    public static IReadOnlyList<LinkInfo> ParseMany(string? input)
    {
        var result = new List<LinkInfo>();
        if (string.IsNullOrWhiteSpace(input))
        {
            return result;
        }

        foreach (var raw in input.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            var token = CleanToken(raw);
            if (token.Length == 0)
            {
                continue;
            }

            result.Add(Parse(token));
        }

        return result;
    }

    public static LinkInfo Parse(string raw)
    {
        var token = CleanToken(raw);
        if (token.Length == 0)
        {
            return Invalid(raw, "Пустая ссылка.");
        }

        if (!token.Contains('.') && !SchemeRegex.IsMatch(token))
        {
            return Invalid(raw, "Не похоже на ссылку YouTube.");
        }

        var candidate = SchemeRegex.IsMatch(token) ? token : "https://" + token;
        if (!Uri.TryCreate(candidate, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return Invalid(raw, "Не похоже на ссылку YouTube.");
        }

        if (!AllowedHosts.Contains(uri.Host))
        {
            return Invalid(raw, "Поддерживается только YouTube.");
        }

        var query = ParseQuery(uri.Query);
        var path = uri.AbsolutePath.TrimEnd('/');
        if (path.Length == 0)
        {
            path = "/";
        }

        var lower = path.ToLowerInvariant();
        var host = uri.Host.ToLowerInvariant();

        if (host is "youtu.be" or "www.youtu.be")
        {
            var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
            var id = segments.Length > 0 ? segments[0] : null;
            return BuildVideoOrPlaylist(raw, id, Get(query, "list"));
        }

        if (lower == "/watch")
        {
            return BuildVideoOrPlaylist(raw, Get(query, "v"), Get(query, "list"));
        }

        if (lower.StartsWith("/shorts/", StringComparison.Ordinal) ||
            lower.StartsWith("/live/", StringComparison.Ordinal) ||
            lower.StartsWith("/embed/", StringComparison.Ordinal) ||
            lower.StartsWith("/v/", StringComparison.Ordinal))
        {
            var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
            var id = segments.Length > 1 ? segments[1] : null;
            return BuildVideoOrPlaylist(raw, id, Get(query, "list"));
        }

        if (lower == "/playlist")
        {
            var list = Get(query, "list");
            if (list is not null && PlaylistIdRegex.IsMatch(list))
            {
                return Playlist(raw, list);
            }

            return Invalid(raw, "Некорректная ссылка на плейлист.");
        }

        if (lower.StartsWith("/@", StringComparison.Ordinal) ||
            lower.StartsWith("/channel/", StringComparison.Ordinal) ||
            lower.StartsWith("/c/", StringComparison.Ordinal) ||
            lower.StartsWith("/user/", StringComparison.Ordinal))
        {
            var normalized = "https://www.youtube.com" + path;
            return new LinkInfo(LinkKind.Channel, raw, normalized);
        }

        if (lower == "/")
        {
            var videoId = Get(query, "v");
            var list = Get(query, "list");
            if (videoId is not null || list is not null)
            {
                return BuildVideoOrPlaylist(raw, videoId, list);
            }
        }

        return Invalid(raw, "Не удалось распознать ссылку YouTube.");
    }

    public static string BuildVideoUrl(string videoId) => $"https://www.youtube.com/watch?v={videoId}";

    public static string BuildPlaylistUrl(string playlistId) => $"https://www.youtube.com/playlist?list={playlistId}";

    private static LinkInfo BuildVideoOrPlaylist(string raw, string? videoId, string? list)
    {
        var validVideo = !string.IsNullOrEmpty(videoId) && VideoIdRegex.IsMatch(videoId);
        var validList = !string.IsNullOrEmpty(list) && PlaylistIdRegex.IsMatch(list);

        if (validVideo)
        {
            var normalized = BuildVideoUrl(videoId!);
            if (validList)
            {
                normalized += "&list=" + list;
            }

            return new LinkInfo(
                LinkKind.Video,
                raw,
                normalized,
                VideoId: videoId,
                PlaylistId: validList ? list : null,
                HasPlaylistContext: validList);
        }

        if (validList)
        {
            return Playlist(raw, list!);
        }

        if (!string.IsNullOrEmpty(videoId))
        {
            return Invalid(raw, "Некорректная ссылка на видео.");
        }

        return Invalid(raw, "В ссылке нет идентификатора видео или плейлиста.");
    }

    private static LinkInfo Playlist(string raw, string list) =>
        new(LinkKind.Playlist, raw, BuildPlaylistUrl(list), PlaylistId: list);

    private static LinkInfo Invalid(string raw, string message) =>
        new(LinkKind.Invalid, raw, string.Empty, Error: message);

    private static string CleanToken(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        return raw.Trim().Trim(LeadingTrimChars).TrimEnd(TrailingTrimChars).Trim();
    }

    private static Dictionary<string, string> ParseQuery(string query)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrEmpty(query))
        {
            return result;
        }

        foreach (var pair in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var separator = pair.IndexOf('=');
            var rawKey = separator < 0 ? pair : pair[..separator];
            var rawValue = separator < 0 ? string.Empty : pair[(separator + 1)..];
            string key;
            string value;
            try
            {
                key = Uri.UnescapeDataString(rawKey.Replace('+', ' '));
                value = Uri.UnescapeDataString(rawValue.Replace('+', ' '));
            }
            catch (UriFormatException)
            {
                continue;
            }

            if (key.Length > 0)
            {
                result.TryAdd(key, SpacesRegex.Replace(value, string.Empty));
            }
        }

        return result;
    }

    private static string? Get(Dictionary<string, string> query, string key) =>
        query.TryGetValue(key, out var value) ? value : null;
}

