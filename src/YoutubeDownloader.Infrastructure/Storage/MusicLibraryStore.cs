using YoutubeDownloader.Infrastructure.Logging;

namespace YoutubeDownloader.Infrastructure.Storage;

public sealed class MusicLibraryData
{
    public List<string> Folders { get; set; } = new();
    public List<string> Tracks { get; set; } = new();
    public double Volume { get; set; } = 0.8;
}

/// <summary>Persistent music library: selected folders, track paths and player volume. Never deletes audio files.</summary>
public sealed class MusicLibraryStore
{
    private readonly AppPaths _paths;
    private readonly object _gate = new();

    public MusicLibraryStore(AppPaths paths)
    {
        _paths = paths;
    }

    public MusicLibraryData Load()
    {
        try
        {
            var data = AtomicJsonFile.Read<MusicLibraryData>(_paths.MusicFile, out var corrupted);
            if (corrupted)
            {
                AppLog.Warn("music.json was corrupted; the music library starts empty.");
            }

            return data ?? new MusicLibraryData();
        }
        catch (Exception ex)
        {
            AppLog.Error("Failed to load the music library.", ex);
            return new MusicLibraryData();
        }
    }

    public void Save(MusicLibraryData data)
    {
        lock (_gate)
        {
            try
            {
                _paths.EnsureDataDirectory();
                AtomicJsonFile.Write(_paths.MusicFile, data);
            }
            catch (Exception ex)
            {
                AppLog.Error("Failed to save the music library.", ex);
            }
        }
    }
}

