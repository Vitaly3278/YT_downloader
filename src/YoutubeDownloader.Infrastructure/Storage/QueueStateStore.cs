using YoutubeDownloader.Core.Models;
using YoutubeDownloader.Infrastructure.Logging;

namespace YoutubeDownloader.Infrastructure.Storage;

/// <summary>Snapshot of unfinished queue items, used to offer "Continue" after a crash or exit.</summary>
public sealed class QueueStateStore
{
    private readonly AppPaths _paths;
    private readonly object _gate = new();

    public QueueStateStore(AppPaths paths)
    {
        _paths = paths;
    }

    public void Save(IEnumerable<DownloadTask> tasks)
    {
        lock (_gate)
        {
            try
            {
                _paths.EnsureDataDirectory();
                AtomicJsonFile.Write(_paths.QueueFile, tasks.ToList());
            }
            catch (Exception ex)
            {
                AppLog.Error("Failed to save queue state.", ex);
            }
        }
    }

    public List<DownloadTask> Load()
    {
        try
        {
            var items = AtomicJsonFile.Read<List<DownloadTask>>(_paths.QueueFile, out var corrupted);
            if (corrupted)
            {
                AppLog.Warn("queue.json was corrupted; the queue was not restored.");
            }

            return items ?? new List<DownloadTask>();
        }
        catch (Exception ex)
        {
            AppLog.Error("Failed to load queue state.", ex);
            return new List<DownloadTask>();
        }
    }
}

