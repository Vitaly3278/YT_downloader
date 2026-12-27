using YoutubeDownloader.Core.Models;
using YoutubeDownloader.Core.Parsing;

namespace YoutubeDownloader.Tests;

public static class LinkParserTests
{
    [Fact]
    public static void WatchLink_WithPlaylist_RemembersBoth()
    {
        var link = LinkParser.Parse("https://www.youtube.com/watch?v=dQw4w9WgXcQ&list=PL12345&t=42s");
        Assert.Equal(LinkKind.Video, link.Kind);
        Assert.Equal("dQw4w9WgXcQ", link.VideoId);
        Assert.Equal("PL12345", link.PlaylistId);
        Assert.True(link.HasPlaylistContext);
        Assert.Equal("https://www.youtube.com/watch?v=dQw4w9WgXcQ&list=PL12345", link.NormalizedUrl);
        Assert.Equal("https://www.youtube.com/playlist?list=PL12345", link.PlaylistUrl);
    }

    [Fact]
    public static void CommonVideoUrlShapes_AreRecognized()
    {
        Assert.Equal("dQw4w9WgXcQ", LinkParser.Parse("https://youtu.be/dQw4w9WgXcQ?si=abc").VideoId);
        Assert.Equal("dQw4w9WgXcQ", LinkParser.Parse("https://www.youtube.com/shorts/dQw4w9WgXcQ").VideoId);
        Assert.Equal("dQw4w9WgXcQ", LinkParser.Parse("https://m.youtube.com/watch?v=dQw4w9WgXcQ").VideoId);
        Assert.Equal("dQw4w9WgXcQ", LinkParser.Parse("https://music.youtube.com/watch?v=dQw4w9WgXcQ").VideoId);
        Assert.Equal("dQw4w9WgXcQ", LinkParser.Parse("https://www.youtube.com/embed/dQw4w9WgXcQ").VideoId);
        Assert.Equal("dQw4w9WgXcQ", LinkParser.Parse("https://www.youtube.com/live/dQw4w9WgXcQ").VideoId);
        Assert.Equal("dQw4w9WgXcQ", LinkParser.Parse("youtube.com/watch?v=dQw4w9WgXcQ").VideoId);
        Assert.Equal("dQw4w9WgXcQ", LinkParser.Parse("(https://youtu.be/dQw4w9WgXcQ).").VideoId);
        Assert.Equal("dQw4w9WgXcQ", LinkParser.Parse("https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ").VideoId);
    }

    [Fact]
    public static void PlaylistLink_IsRecognized()
    {
        var link = LinkParser.Parse("https://www.youtube.com/playlist?list=PLabc_DEF-123");
        Assert.Equal(LinkKind.Playlist, link.Kind);
        Assert.Equal("PLabc_DEF-123", link.PlaylistId);
        Assert.Equal(LinkKind.Playlist, LinkParser.Parse("https://www.youtube.com/watch?list=PLabc_DEF-123").Kind);
        Assert.Equal(LinkKind.Playlist, LinkParser.Parse("https://youtu.be/?list=PLabc_DEF-123").Kind);
    }

    [Fact]
    public static void ChannelLinks_AreClassifiedAsChannel()
    {
        Assert.Equal(LinkKind.Channel, LinkParser.Parse("https://www.youtube.com/@SomeChannel").Kind);
        Assert.Equal(LinkKind.Channel, LinkParser.Parse("https://www.youtube.com/channel/UC1234567890").Kind);
        Assert.Equal(LinkKind.Channel, LinkParser.Parse("https://www.youtube.com/c/OldName/videos").Kind);
        Assert.Equal(LinkKind.Channel, LinkParser.Parse("https://www.youtube.com/user/LegacyUser").Kind);
    }

    [Fact]
    public static void InvalidAndForeignLinks_AreRejectedWithHumanMessage()
    {
        var foreign = LinkParser.Parse("https://vimeo.com/123456");
        Assert.Equal(LinkKind.Invalid, foreign.Kind);
        Assert.Contains("только YouTube", foreign.Error ?? "");

        var garbage = LinkParser.Parse("just some words");
        Assert.Equal(LinkKind.Invalid, garbage.Kind);
        Assert.Contains("Не похоже", garbage.Error ?? "");

        var shortId = LinkParser.Parse("https://www.youtube.com/watch?v=tooShort");
        Assert.Equal(LinkKind.Invalid, shortId.Kind);
        Assert.Contains("Некорректная", shortId.Error ?? "");

        Assert.Equal(LinkKind.Invalid, LinkParser.Parse("https://www.youtube.com/playlist").Kind);
        Assert.Equal(LinkKind.Invalid, LinkParser.Parse("").Kind);
    }

    [Fact]
    public static void ParseMany_SplitsByWhitespaceAndNewlines()
    {
        var text = "  https://youtu.be/dQw4w9WgXcQ \r\n https://www.youtube.com/watch?v=aaaaaaaaaaa, https://www.youtube.com/playlist?list=PL123  ";
        var links = LinkParser.ParseMany(text);
        Assert.Equal(3, links.Count);
        Assert.Equal(LinkKind.Video, links[0].Kind);
        Assert.Equal(LinkKind.Video, links[1].Kind);
        Assert.Equal("aaaaaaaaaaa", links[1].VideoId);
        Assert.Equal(LinkKind.Playlist, links[2].Kind);
        Assert.Equal(0, LinkParser.ParseMany("   ").Count);
    }
}

