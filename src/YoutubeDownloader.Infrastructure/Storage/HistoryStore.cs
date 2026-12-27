using YoutubeDownloader.Core.Models;
using YoutubeDownloader.Infrastructure.Logging;

namespace YoutubeDownloader.Infrastructure.Storage;

/// <summary>Persistent download history. Images and other files are never touched when history is cleared.</summary>
public sealed class HistoryStore
{
    private readonly AppPaths _paths;
    private readonly object _gate = new();
    private readonly List<DownloadTask> _items;
    private int _limit = 500;

    public HistoryStore(AppPaths paths)
    {
        _paths = paths;
        _items = Load();
    }

    public int Limit
    {
        get => _limit;
        set
        {
            _limit = Math.Clamp(value, 20, 5000);
            lock (_gate)
            {
                if (TrimUnlocked())
                {
                    SaveUnlocked();
                }
            }
        }
    }

    public event EventHandler? Changed;

    public IReadOnlyList<DownloadTask> GetAll()
    {
        lock (_gate)
        {
            return _items
                .OrderByDescending(x => x.FinishedAt ?? x.CreatedAt)
                .ToList();
        }
    }

    public bool ContainsCompleted(string videoId)
    {
        lock (_gate)
        {
            return _items.Any(x => x.Status == DownloadStatus.Completed && x.VideoId == videoId);
        }
    }

    public void AddOrUpdate(DownloadTask task)
    {
        lock (_gate)
        {
            var copy = AtomicJsonFile.Clone(task);
            _items.RemoveAll(x => x.Id == copy.Id);
            _items.Add(copy);
            TrimUnlocked();
            SaveUnlocked();
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Remove(Guid id)
    {
        lock (_gate)
        {
            if (_items.RemoveAll(x => x.Id == id) == 0)
            {
                return;
            }

            SaveUnlocked();
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Clear()
    {
        lock (_gate)
        {
            if (_items.Count == 0)
            {
                return;
            }

            _items.Clear();
            SaveUnlocked();
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    private List<DownloadTask> Load()
    {
        try
        {
            var items = AtomicJsonFile.Read<List<DownloadTask>>(_paths.HistoryFile, out var corrupted);
            if (corrupted)
            {
                AppLog.Warn("history.json was corrupted; an empty history is used.");
            }

            return items ?? new List<DownloadTask>();
        }
        catch (Exception ex)
        {
            AppLog.Error("Failed to load history.", ex);
            return new List<DownloadTask>();
        }
    }

    private bool TrimUnlocked()
    {
        if (_items.Count <= _limit)
        {
            return false;
        }

        var remove = _items
            .OrderBy(x => x.FinishedAt ?? x.CreatedAt)
            .Take(_items.Count - _limit)
            .Select(x => x.Id)
            .ToHashSet();
        _items.RemoveAll(x => remove.Contains(x.Id));
        return true;
    }

    private void SaveUnlocked()
    {
        try
        {
            _paths.EnsureDataDirectory();
            AtomicJsonFile.Write(_paths.HistoryFile, _items);
        }
        catch (Exception ex)
        {
            AppLog.Error("Failed to save history.", ex);
        }
    }
}

