using YoutubeDownloader.Infrastructure.Filesystem;

namespace YoutubeDownloader.Tests;

public static class FolderAccessTests
{
    [Fact]
    public static void WritableProbe_CreatesDirectoryAndRejectsFilesAndEmptyPaths()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ytd-folder-probe-" + Guid.NewGuid().ToString("N"));
        try
        {
            Assert.False(Directory.Exists(dir));
            Assert.True(FolderAccess.IsWritable(dir));
            Assert.True(Directory.Exists(dir));
            Assert.Equal(0, Directory.GetFiles(dir).Length);

            var file = Path.Combine(dir, "existing-file.txt");
            File.WriteAllText(file, "x");
            Assert.False(FolderAccess.IsWritable(file));
            Assert.False(FolderAccess.IsWritable(""));
            Assert.False(FolderAccess.IsWritable("   "));
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, true);
            }
        }
    }

    [Fact]
    public static void FallbackCandidates_AreDistinctAndIncludeDataFolder()
    {
        var current = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "YouTube Downloader");
        var data = Path.Combine(Path.GetTempPath(), "ytd-data-" + Guid.NewGuid().ToString("N"));
        var candidates = FolderAccess.GetFallbackCandidates(current, data);
        Assert.True(candidates.Count >= 1);
        Assert.Contains(Path.Combine(data, "downloads"), candidates);
        Assert.DoesNotContain(current, candidates);
        Assert.Equal(candidates.Distinct(StringComparer.OrdinalIgnoreCase).Count(), candidates.Count);
    }
}

