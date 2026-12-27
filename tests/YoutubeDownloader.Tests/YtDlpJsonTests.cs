using System.Text.Json;
using YoutubeDownloader.Core.Media;

namespace YoutubeDownloader.Tests;

public static class YtDlpJsonTests
{
    private const string VideoJson = """
        {
          "id": "dQw4w9WgXcQ",
          "title": "  Тестовое видео  ",
          "channel": "Канал X",
          "duration": 212.4,
          "is_live": false,
          "formats": [
            { "height": 360 },
            { "height": 1080 },
            { "height": null },
            { "height": 720 }
          ]
        }
        """;

    private const string PlaylistJson = """
        {
          "_type": "playlist",
          "title": "Мой плейлист",
          "uploader": "Автор канала",
          "entries": [
            { "id": "dQw4w9WgXcQ", "title": "Первый", "duration": 100, "channel": "Канал 1" },
            { "id": "aaaaaaaaaaa", "title": "[Private video]" },
            { "id": "too-short", "title": "Служебная запись" },
            { "id": "bbbbbbbbbbb", "title": "Третий", "duration": 50 }
          ]
        }
        """;

    [Fact]
    public static void Video_IsMappedWithThumbnailDurationAndMaxHeight()
    {
        var video = YtDlpJson.ParseVideo(VideoJson, "https://www.youtube.com/watch?v=dQw4w9WgXcQ");
        Assert.Equal("dQw4w9WgXcQ", video.VideoId);
        Assert.Equal("Тестовое видео", video.Title);
        Assert.Equal("Канал X", video.Channel);
        Assert.Equal(212.4, video.DurationSeconds);
        Assert.Equal(1080, video.MaxHeight);
        Assert.Equal(false, video.IsLive);
        Assert.Equal("https://www.youtube.com/watch?v=dQw4w9WgXcQ", video.Url);
        Assert.Equal("https://i.ytimg.com/vi/dQw4w9WgXcQ/mqdefault.jpg", video.ThumbnailUrl);
        Assert.True(video.IsAvailable);
    }

    [Fact]
    public static void Video_MissingFieldsGetSafeFallbacks()
    {
        var video = YtDlpJson.ParseVideo("""{"id":"dQw4w9WgXcQ","uploader":"Автор"}""", "https://www.youtube.com/watch?v=dQw4w9WgXcQ");
        Assert.Equal("Без названия", video.Title);
        Assert.Equal("Автор", video.Channel);
        Assert.Equal(0, video.DurationSeconds);
        Assert.Equal(null, video.MaxHeight);
        Assert.Equal("https://i.ytimg.com/vi/dQw4w9WgXcQ/mqdefault.jpg", video.ThumbnailUrl);
    }

    [Fact]
    public static void Video_PlaylistWrapperUsesFirstEntry()
    {
        var json = """{"_type":"playlist","entries":[{"id":"dQw4w9WgXcQ","title":"Из обёртки"}]}""";
        var video = YtDlpJson.ParseVideo(json, "https://www.youtube.com/watch?v=dQw4w9WgXcQ");
        Assert.Equal("Из обёртки", video.Title);
        Assert.Equal("dQw4w9WgXcQ", video.VideoId);
    }

    [Fact]
    public static void Playlist_IsExpandedWithUnavailableEntriesMarked()
    {
        var playlist = YtDlpJson.ParsePlaylist(PlaylistJson, "PLtest", "https://www.youtube.com/playlist?list=PLtest");
        Assert.Equal("Мой плейлист", playlist.Title);
        Assert.Equal("Автор канала", playlist.Channel);
        Assert.Equal(3, playlist.Entries.Count);

        var first = playlist.Entries[0];
        Assert.Equal("Первый", first.Title);
        Assert.Equal("Канал 1", first.Channel);
        Assert.Equal(1, first.PlaylistIndex);
        Assert.True(first.IsAvailable);
        Assert.Equal("Мой плейлист", first.PlaylistTitle);
        Assert.Equal("PLtest", first.PlaylistId);

        var second = playlist.Entries[1];
        Assert.Equal("aaaaaaaaaaa", second.VideoId);
        Assert.Equal("Недоступное видео", second.Title);
        Assert.False(second.IsAvailable);
        Assert.True(second.UnavailableReason is not null);
        Assert.Equal(2, second.PlaylistIndex);
        Assert.Equal("Автор канала", second.Channel);

        var third = playlist.Entries[2];
        Assert.Equal("Третий", third.Title);
        Assert.Equal(3, third.PlaylistIndex);
        Assert.Equal(50, third.DurationSeconds);
    }

    [Fact]
    public static void Playlist_WithoutEntriesOrWithNulls_IsHandled()
    {
        var empty = YtDlpJson.ParsePlaylist("""{"title":"Пустой"}""", "PL1", "https://www.youtube.com/playlist?list=PL1");
        Assert.Equal("Пустой", empty.Title);
        Assert.Equal(0, empty.Entries.Count);
        var withNulls = YtDlpJson.ParsePlaylist("""{"title":"П","entries":[null,{"id":"dQw4w9WgXcQ","title":"Ок"}]}""", "PL1", "https://www.youtube.com/playlist?list=PL1");
        Assert.Equal(1, withNulls.Entries.Count);
    }

    [Fact]
    public static void InvalidJson_Throws()
    {
        Assert.Throws<JsonException>(() => YtDlpJson.ParseVideo("{not json", "https://youtu.be/dQw4w9WgXcQ"));
        Assert.Throws<JsonException>(() => YtDlpJson.ParsePlaylist("[]", "PL1", "https://www.youtube.com/playlist?list=PL1"));
    }
}

