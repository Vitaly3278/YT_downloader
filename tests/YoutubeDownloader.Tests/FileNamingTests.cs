using System.Text.RegularExpressions;
using YoutubeDownloader.Core.Formatting;

namespace YoutubeDownloader.Tests;

public static class FileNamingTests
{
    private static FileNamingContext Context(string title = "Урок: C# / WPF?") =>
        new(title, "Канал|Автор", "dQw4w9WgXcQ", "1080p", 7, new DateTime(2026, 12, 27));

    [Fact]
    public static void DefaultTemplate_ExpandsAndSanitizes()
    {
        var name = FileNamingService.BuildBaseName("{title} [{id}]", Context());
        Assert.False(name.Contains(':'));
        Assert.False(name.Contains('/'));
        Assert.False(name.Contains('?'));
        Assert.Contains("[dQw4w9WgXcQ]", name);
        Assert.Contains("Урок", name);
        Assert.False(name.EndsWith(' '));
    }

    [Fact]
    public static void AllTokens_AreExpanded()
    {
        var name = FileNamingService.BuildBaseName("{channel} - {index} - {quality} - {date}", Context());
        Assert.Contains("Канал Автор", name);
        Assert.Contains("07", name);
        Assert.Contains("1080p", name);
        Assert.Contains("2026-12-27", name);
    }

    [Fact]
    public static void UnknownToken_RemainsLiteral_EmptyTemplateUsesDefault()
    {
        var name = FileNamingService.BuildBaseName("{title} {unknown}", Context("Тест"));
        Assert.Contains("{unknown}", name);
        var fallback = FileNamingService.BuildBaseName("   ", Context("Тест"));
        Assert.Equal("Тест [dQw4w9WgXcQ]", fallback);
    }

    [Fact]
    public static void PathTraversal_IsNeutralized()
    {
        var name = FileNamingService.BuildBaseName("{title}", Context("../../evil\\..\\file"));
        Assert.False(name.Contains('/'));
        Assert.False(name.Contains('\\'));
        Assert.False(name.Contains(".."));
        var folder = FileNamingService.SanitizeFolderName("../../Мой плейлист: 1");
        Assert.False(folder.Contains('/'));
        Assert.False(folder.Contains('\\'));
    }

    [Fact]
    public static void ReservedNamesAndLengths_AreHandled()
    {
        Assert.Equal("_CON", FileNamingService.Sanitize("CON", 120, "video"));
        Assert.Equal("_con.txt", FileNamingService.Sanitize("con.txt", 120, "video"));
        var longName = FileNamingService.Sanitize(new string('я', 500), FileNamingService.MaxBaseNameLength, "video");
        Assert.True(longName.Length <= FileNamingService.MaxBaseNameLength);
        Assert.Equal("video", FileNamingService.Sanitize("...", 120, "video"));
        Assert.Equal("Плейлист", FileNamingService.SanitizeFolderName("  "));
    }

    [Fact]
    public static void EnsureUniqueBaseName_AvoidsFilesPartsAndReservedNames()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ytd-naming-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "Video.mp4"), "x");
            File.WriteAllText(Path.Combine(dir, "Video (1).mp4.part"), "x");
            var reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var name = FileNamingService.EnsureUniqueBaseName(dir, "Video", ".mp4", reserved);
            Assert.Equal("Video (2)", name);
            Assert.True(reserved.Contains(name));
            var next = FileNamingService.EnsureUniqueBaseName(dir, "Video", ".mp4", reserved);
            Assert.Equal("Video (3)", next);
            Assert.Equal("Other", FileNamingService.EnsureUniqueBaseName(dir, "Other", ".mp4", reserved));

            // MP3 base names are capped at 30 characters, including the collision suffix.
            var mp3Reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var longMp3 = new string('я', 40);
            var firstMp3 = FileNamingService.EnsureUniqueBaseName(dir, longMp3, ".mp3", mp3Reserved);
            var secondMp3 = FileNamingService.EnsureUniqueBaseName(dir, longMp3, ".mp3", mp3Reserved);
            Assert.Equal(30, firstMp3.Length);
            Assert.Equal(30, secondMp3.Length);
            Assert.NotEqual(firstMp3, secondMp3);
            Assert.True(secondMp3.EndsWith(" 1"));

            // MP3 naming: "Artist - Title", only readable text, no emoji/punctuation, max 30 chars.
            Assert.Equal("Nirvana - Smells", FileNamingService.BuildMp3BaseName("Nirvana", "Smells 🎸"));
            var splitTitle = FileNamingService.BuildMp3BaseName(null, "🎵 Наутилус Помпилиус - Крылья (dermx Remix) 2026 ✨", "de mus.");
            Assert.Equal("Наутилус Помпилиус - Крылья", splitTitle);
            Assert.False(splitTitle.Contains("🎵"));
            Assert.False(splitTitle.Contains('('));
            Assert.True(FileNamingService.BuildMp3BaseName("Очень длинное название группы", "Очень длинное название песни").Length <= 30);
            Assert.Contains(" - ", FileNamingService.BuildMp3BaseName("Очень длинное название группы", "Очень длинное название песни"));
            Assert.Equal("Artist - Трек", FileNamingService.BuildMp3BaseName("Artist🎤", "🔥🎵"));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public static void PercentSigns_AreEscapedForYtDlp()
    {
        Assert.Equal("100%% готово", FileNamingService.EscapeYtDlpTemplate("100% готово"));
        var name = FileNamingService.BuildBaseName("{title}", Context("100% результат"));
        Assert.Contains("%", name);
    }
}
