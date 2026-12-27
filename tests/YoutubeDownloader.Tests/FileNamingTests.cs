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

