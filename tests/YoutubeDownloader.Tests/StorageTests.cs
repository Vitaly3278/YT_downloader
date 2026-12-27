using YoutubeDownloader.Core.Models;
using YoutubeDownloader.Infrastructure;
using YoutubeDownloader.Infrastructure.Storage;

namespace YoutubeDownloader.Tests;

public static class StorageTests
{
    private static string TempDir(string label)
    {
        var dir = Path.Combine(Path.GetTempPath(), "ytd-tests", label + "-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    [Fact]
    public static void AppSettings_NormalizeClampsAndFixesValues()
    {
        var settings = new AppSettings
        {
            DefaultOutputFolder = "  ",
            ConcurrentDownloads = 99,
            DefaultMp3Bitrate = 500,
            FilenameTemplate = "",
            Theme = "Neon",
            HistoryLimit = 1,
            PlaylistWarningThreshold = 1,
        };
        settings.Normalize();
        Assert.False(string.IsNullOrWhiteSpace(settings.DefaultOutputFolder));
        Assert.Equal(4, settings.ConcurrentDownloads);
        Assert.Equal(320, settings.DefaultMp3Bitrate);
        Assert.Equal(AppSettings.DefaultTemplate, settings.FilenameTemplate);
        Assert.Equal("System", settings.Theme);
        Assert.Equal(50, settings.HistoryLimit);
        Assert.Equal(10, settings.PlaylistWarningThreshold);

        settings.ConcurrentDownloads = 0;
        settings.Normalize();
        Assert.Equal(1, settings.ConcurrentDownloads);
        Assert.Equal(192, AppSettings.NearestBitrate(190));
        Assert.Equal(128, AppSettings.NearestBitrate(60));
    }

    [Fact]
    public static void SettingsService_PersistsAndRaisesEvent()
    {
        var dir = TempDir("settings");
        try
        {
            var paths = new AppPaths(dir);
            var service = new SettingsService(paths);
            var raised = 0;
            service.Changed += (_, _) => raised++;
            service.Update(s =>
            {
                s.ConcurrentDownloads = 3;
                s.FilenameTemplate = "{channel} - {title}";
                s.DefaultFormat = DownloadFormat.Mp3;
            });
            Assert.Equal(1, raised);
            Assert.True(File.Exists(paths.SettingsFile));

            var again = new SettingsService(paths);
            Assert.Equal(3, again.Settings.ConcurrentDownloads);
            Assert.Equal("{channel} - {title}", again.Settings.FilenameTemplate);
            Assert.Equal(DownloadFormat.Mp3, again.Settings.DefaultFormat);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public static void SettingsService_CorruptedFileFallsBackToDefaultsAndKeepsBackup()
    {
        var dir = TempDir("settings-bad");
        try
        {
            var paths = new AppPaths(dir);
            paths.EnsureDataDirectory();
            File.WriteAllText(paths.SettingsFile, "{ definitely not json");
            var service = new SettingsService(paths);
            Assert.Equal(2, service.Settings.ConcurrentDownloads);
            Assert.True(File.Exists(paths.SettingsFile + ".corrupt"));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public static void AtomicJsonFile_CloneIsIndependent()
    {
        var original = new DownloadTask { Title = "Оригинал", Format = DownloadFormat.Mp3, Quality = VideoQuality.P1440 };
        var clone = AtomicJsonFile.Clone(original);
        clone.Title = "Изменён";
        clone.Format = DownloadFormat.Mp4;
        Assert.Equal("Оригинал", original.Title);
        Assert.Equal(DownloadFormat.Mp3, original.Format);
        var roundTrip = AtomicJsonFile.Clone(clone);
        Assert.Equal("Изменён", roundTrip.Title);
        Assert.Equal(VideoQuality.P1440, roundTrip.Quality);
    }

    [Fact]
    public static void HistoryStore_AddsOrdersDeduplicatesAndClearsWithoutTouchingFiles()
    {
        var dir = TempDir("history");
        try
        {
            var paths = new AppPaths(dir);
            var store = new HistoryStore(paths);
            var file = Path.Combine(dir, "keep.mp4");
            File.WriteAllText(file, "video bytes");
            var first = new DownloadTask
            {
                Id = Guid.NewGuid(), VideoId = "dQw4w9WgXcQ", Title = "Первый", Status = DownloadStatus.Completed,
                Format = DownloadFormat.Mp4, Quality = VideoQuality.P1080, FinishedAt = new DateTime(2026, 1, 1), FinalPath = file,
            };
            var second = new DownloadTask
            {
                Id = Guid.NewGuid(), VideoId = "aaaaaaaaaaa", Title = "Второй", Status = DownloadStatus.Failed,
                FinishedAt = new DateTime(2026, 2, 1),
            };
            store.AddOrUpdate(first);
            store.AddOrUpdate(second);
            var all = store.GetAll();
            Assert.Equal(2, all.Count);
            Assert.Equal("Второй", all[0].Title);
            Assert.True(store.ContainsCompleted("dQw4w9WgXcQ"));
            Assert.False(store.ContainsCompleted("aaaaaaaaaaa"));

            first.Title = "Мутировали после сохранения";
            Assert.Equal("Первый", store.GetAll().Single(x => x.Id == first.Id).Title);

            store.Clear();
            Assert.Equal(0, store.GetAll().Count);
            Assert.True(File.Exists(file));

            var reloaded = new HistoryStore(paths);
            Assert.Equal(0, reloaded.GetAll().Count);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public static void HistoryStore_TrimsOldestAndFiresChanged()
    {
        var dir = TempDir("history-limit");
        try
        {
            var store = new HistoryStore(new AppPaths(dir)) { Limit = 20 };
            for (var i = 0; i < 25; i++)
            {
                store.AddOrUpdate(new DownloadTask
                {
                    Id = Guid.NewGuid(), Title = "Запись " + i, Status = DownloadStatus.Completed,
                    FinishedAt = new DateTime(2026, 1, 1).AddMinutes(i),
                });
            }

            var all = store.GetAll();
            Assert.Equal(20, all.Count);
            Assert.Equal("Запись 24", all[0].Title);
            Assert.Equal("Запись 5", all[^1].Title);
            var events = 0;
            store.Changed += (_, _) => events++;
            store.Clear();
            Assert.Equal(1, events);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public static void QueueStateStore_RoundTripsAndSurvivesCorruption()
    {
        var dir = TempDir("queue");
        try
        {
            var paths = new AppPaths(dir);
            var store = new QueueStateStore(paths);
            var tasks = new List<DownloadTask>
            {
                new() { Id = Guid.NewGuid(), Title = "В очереди", Status = DownloadStatus.Queued, Format = DownloadFormat.Mp3 },
                new() { Id = Guid.NewGuid(), Title = "Качается", Status = DownloadStatus.Downloading, OutputBaseName = "Файл [id]" },
            };
            store.Save(tasks);
            var loaded = store.Load();
            Assert.Equal(2, loaded.Count);
            Assert.Equal("Качается", loaded[1].Title);
            Assert.Equal(DownloadFormat.Mp3, loaded[0].Format);
            File.WriteAllText(paths.QueueFile, "#broken");
            Assert.Equal(0, store.Load().Count);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public static void HistoryStore_BrokenFileReturnsEmpty()
    {
        var dir = TempDir("history-bad");
        try
        {
            var paths = new AppPaths(dir);
            paths.EnsureDataDirectory();
            File.WriteAllText(paths.HistoryFile, "not json at all {");
            Assert.Equal(0, new HistoryStore(paths).GetAll().Count);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}
