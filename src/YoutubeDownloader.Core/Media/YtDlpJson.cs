using System.Globalization;
using System.Text.Json;
using YoutubeDownloader.Core.Models;
using YoutubeDownloader.Core.Parsing;

namespace YoutubeDownloader.Core.Media;

/// <summary>Translates yt-dlp's JSON structures into the small domain models used by the UI.</summary>
public static class YtDlpJson
{
    public static VideoMetadata ParseVideo(string json, string fallbackUrl)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;

        if (root.ValueKind == JsonValueKind.Object &&
            GetString(root, "_type") == "playlist" &&
            root.TryGetProperty("entries", out var entries) &&
            entries.ValueKind == JsonValueKind.Array)
        {
            foreach (var entry in entries.EnumerateArray())
            {
                if (entry.ValueKind == JsonValueKind.Object)
                {
                    root = entry;
                    break;
                }
            }
        }

        var id = GetString(root, "id");
        if (string.IsNullOrWhiteSpace(id))
        {
            var parsed = LinkParser.Parse(fallbackUrl);
            id = parsed.VideoId ?? "";
        }

        var title = GetString(root, "title");
        var channel = GetString(root, "channel") ?? GetString(root, "uploader") ?? GetString(root, "creator") ?? "";
        var artist = GetString(root, "artist") ?? GetString(root, "creator") ?? "";

        var video = new VideoMetadata
        {
            VideoId = id,
            Title = string.IsNullOrWhiteSpace(title) ? "Без названия" : title.Trim(),
            Channel = string.IsNullOrWhiteSpace(channel) ? "Неизвестный канал" : channel.Trim(),
            Artist = artist.Trim(),
            Url = string.IsNullOrWhiteSpace(id) ? fallbackUrl : LinkParser.BuildVideoUrl(id),
            ThumbnailUrl = ThumbnailFor(id),
            DurationSeconds = GetDouble(root, "duration") ?? 0,
            MaxHeight = ReadMaxHeight(root),
            IsLive = GetBool(root, "is_live") ?? false,
            IsAvailable = true,
        };

        var availability = GetString(root, "availability");
        if (!string.IsNullOrEmpty(availability) &&
            (availability.Equals("private", StringComparison.OrdinalIgnoreCase) ||
             availability.Equals("needs_auth", StringComparison.OrdinalIgnoreCase) ||
             availability.Equals("subscriber_only", StringComparison.OrdinalIgnoreCase)))
        {
            video.IsAvailable = false;
            video.UnavailableReason = "Видео недоступно без входа в аккаунт.";
        }

        return video;
    }

    public static PlaylistMetadata ParsePlaylist(string json, string playlistId, string fallbackUrl)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new JsonException("Playlist root is not an object.");
        }

        var title = GetString(root, "title");
        var playlistChannel = GetString(root, "channel") ?? GetString(root, "uploader") ?? "";
        var playlist = new PlaylistMetadata
        {
            PlaylistId = playlistId,
            Title = string.IsNullOrWhiteSpace(title) ? "Плейлист" : title.Trim(),
            Channel = playlistChannel.Trim(),
            Url = string.IsNullOrWhiteSpace(fallbackUrl) ? LinkParser.BuildPlaylistUrl(playlistId) : fallbackUrl,
        };

        if (!root.TryGetProperty("entries", out var entriesElement) || entriesElement.ValueKind != JsonValueKind.Array)
        {
            return playlist;
        }

        var index = 0;
        foreach (var entry in entriesElement.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            if (GetString(entry, "_type") is "playlist" or "multi_video")
            {
                continue;
            }

            var id = GetString(entry, "id");
            if (string.IsNullOrWhiteSpace(id) || id.Length != 11)
            {
                continue;
            }

            index++;
            var entryTitle = GetString(entry, "title")?.Trim();
            var unavailable = IsUnavailableMarker(entryTitle) ||
                              string.Equals(GetString(entry, "availability"), "private", StringComparison.OrdinalIgnoreCase);
            var channel = GetString(entry, "channel") ?? GetString(entry, "uploader") ?? playlist.Channel;
            var entryArtist = GetString(entry, "artist") ?? GetString(entry, "creator") ?? "";
            var video = new VideoMetadata
            {
                VideoId = id,
                Title = unavailable
                    ? "Недоступное видео"
                    : string.IsNullOrWhiteSpace(entryTitle) ? $"Видео {index}" : entryTitle,
                Channel = string.IsNullOrWhiteSpace(channel) ? "Неизвестный канал" : channel.Trim(),
                Artist = entryArtist.Trim(),
                Url = LinkParser.BuildVideoUrl(id),
                ThumbnailUrl = ThumbnailFor(id),
                DurationSeconds = GetDouble(entry, "duration") ?? 0,
                IsLive = GetBool(entry, "is_live") ?? false,
                IsAvailable = !unavailable,
                UnavailableReason = unavailable ? "Видео удалено, приватное или скрыто автором." : null,
                PlaylistId = playlistId,
                PlaylistTitle = playlist.Title,
                PlaylistIndex = index,
            };
            playlist.Entries.Add(video);
        }

        return playlist;
    }

    public static string ThumbnailFor(string? videoId) =>
        string.IsNullOrWhiteSpace(videoId) || videoId.Length != 11
            ? string.Empty
            : $"https://i.ytimg.com/vi/{videoId}/mqdefault.jpg";

    private static bool IsUnavailableMarker(string? title)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return false;
        }

        var lower = title.Trim().ToLowerInvariant();
        return lower is "[private video]" or "[deleted video]" or "[unavailable video]" or "private video" or "deleted video" ||
               (lower.StartsWith("[", StringComparison.Ordinal) && lower.EndsWith("video]", StringComparison.Ordinal));
    }

    private static int? ReadMaxHeight(JsonElement root)
    {
        if (!root.TryGetProperty("formats", out var formats) || formats.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        int? max = null;
        foreach (var format in formats.EnumerateArray())
        {
            var height = GetDouble(format, "height");
            if (height is not null)
            {
                var value = (int)Math.Round(height.Value);
                if (max is null || value > max)
                {
                    max = value;
                }
            }
        }

        return max;
    }

    private static string? GetString(JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out var value))
        {
            return null;
        }

        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.GetRawText(),
            _ => null,
        };
    }

    private static double? GetDouble(JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out var value))
        {
            return null;
        }

        if (value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number))
        {
            return number;
        }

        if (value.ValueKind == JsonValueKind.String &&
            double.TryParse(value.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed))
        {
            return parsed;
        }

        return null;
    }

    private static bool? GetBool(JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out var value))
        {
            return null;
        }

        return value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => null,
        };
    }
}
