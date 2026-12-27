using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using YoutubeDownloader.App.Mvvm;
using YoutubeDownloader.App.ViewModels;
using YoutubeDownloader.Core.Errors;
using YoutubeDownloader.Core.Formatting;
using YoutubeDownloader.Core.Media;
using YoutubeDownloader.Core.Models;
using YoutubeDownloader.Core.Progress;
using YoutubeDownloader.Infrastructure;
using YoutubeDownloader.Infrastructure.Logging;
using YoutubeDownloader.Infrastructure.Processes;
using YoutubeDownloader.Infrastructure.Storage;
using YoutubeDownloader.Infrastructure.Tools;

namespace YoutubeDownloader.App.Services;

public sealed class BatchFinishedEventArgs : EventArgs
{
    public BatchFinishedEventArgs(BatchViewModel batch)
    {
        Batch = batch;
    }

    public BatchViewModel Batch { get; }
}

/// <summary>
/// Owns the download queue: creates tasks with safe file names, runs up to N at once,
/// tracks progress/cancellation/retries, persists snapshots and notifies the UI.
/// All members are expected to be used on the WPF dispatcher thread.
/// </summary>
public sealed class DownloadManager : ObservableObject, IDisposable
{
    private readonly YtDlpClient _client;
    private readonly ToolsService _tools;
    private readonly SettingsService _settings;
    private readonly HistoryStore _history;
    private readonly QueueStateStore _queueState;
    private readonly List<DownloadItemViewModel> _all = new();
    private readonly Dictionary<string, HashSet<string>> _reservedByDirectory = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<Task> _runTasks = new();
    private readonly DispatcherTimer _autoPauseTimer;
    private readonly DispatcherTimer _autoRetryTimer;
    private int _running;
    private bool _shuttingDown;
    private bool _autoPauseActive;
    private DateTime _autoPauseUntil;
    private int _completedSinceAutoPause;
    private bool _queuePaused;
    private bool _stopRequested;
    private bool _autoRetryScheduled;
    private DateTime _autoRetryAt;
    private int _autoRetryRounds;
    private const double AutoRetryDelaySeconds = 10;

    public DownloadManager(
        YtDlpClient client,
        ToolsService tools,
        SettingsService settings,
        HistoryStore history,
        QueueStateStore queueState)
    {
        _client = client;
        _tools = tools;
        _settings = settings;
        _history = history;
        _queueState = queueState;
        _autoPauseTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(500),
        };
        _autoPauseTimer.Tick += OnAutoPauseTick;
        _autoRetryTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(500),
        };
        _autoRetryTimer.Tick += OnAutoRetryTick;
        _settings.Changed += OnSettingsChanged;
        _history.Limit = Math.Max(20, _settings.Settings.HistoryLimit);
        RestoreFromDisk();
    }

    public ObservableCollection<BatchViewModel> Batches { get; } = new();

    /// <summary>Raised on any queue or task change, including progress updates.</summary>
    public event EventHandler? StateChanged;

    /// <summary>Raised once per batch when every item reached a terminal status.</summary>
    public event EventHandler<BatchFinishedEventArgs>? BatchFinished;

    public int ActiveCount => _all.Count(x => x.Task.Status.IsActive());
    public int TotalTaskCount => _all.Count;
    public int InterruptedCount => _all.Count(x => x.Task.Status == DownloadStatus.Interrupted);
    public int FailedCount => _all.Count(x => x.Task.Status == DownloadStatus.Failed);
    public int CompletedCount => _all.Count(x => x.Task.Status == DownloadStatus.Completed);
    public int CanceledCount => _all.Count(x => x.Task.Status == DownloadStatus.Canceled);
    public int QueuedCount => _all.Count(x => x.Task.Status == DownloadStatus.Queued);
    public bool HasActiveWork => ActiveCount > 0;
    public bool IsShuttingDown => _shuttingDown;

    public bool IsAutoPaused => _autoPauseActive;
    public bool IsQueuePaused => _queuePaused;
    public bool IsStopped => _stopRequested;
    public bool IsAutoRetryScheduled => _autoRetryScheduled;
    public bool HasStoppableWork => ActiveCount > 0 || QueuedCount > 0 || _autoRetryScheduled;
    public int AutoRetrySecondsRemaining => _autoRetryScheduled
        ? Math.Max(0, (int)Math.Ceiling((_autoRetryAt - DateTime.Now).TotalSeconds))
        : 0;

    public string AutoRetryText
    {
        get
        {
            if (!_autoRetryScheduled)
            {
                return "";
            }

            var remaining = AutoRetrySecondsRemaining;
            return $"Автоповтор ошибок через {remaining / 60:00}:{remaining % 60:00} · попытка {_autoRetryRounds + 1}";
        }
    }
    public int AutoPauseSecondsRemaining => _autoPauseActive
        ? Math.Max(0, (int)Math.Ceiling((_autoPauseUntil - DateTime.Now).TotalSeconds))
        : 0;

    public string AutoPauseText
    {
        get
        {
            if (!_autoPauseActive)
            {
                return "";
            }

            var remaining = AutoPauseSecondsRemaining;
            return $"Следующая загрузка начнётся через {remaining / 60:00}:{remaining % 60:00}";
        }
    }

    public double OverallProgressPercent
    {
        get
        {
            var considered = _all.Where(x => x.Task.Status != DownloadStatus.Canceled).ToList();
            if (considered.Count == 0)
            {
                return 0;
            }

            double sum = 0;
            foreach (var item in considered)
            {
                sum += item.Task.Status switch
                {
                    DownloadStatus.Completed => 100,
                    DownloadStatus.Downloading or DownloadStatus.Processing => Math.Clamp(item.Task.ProgressPercent, 0, 100),
                    _ => 0,
                };
            }

            return sum / considered.Count;
        }
    }

    public BatchViewModel EnqueueBatch(IReadOnlyList<DownloadRequest> requests, BatchOptions options, string? titleOverride = null)
    {
        if (requests is null || requests.Count == 0)
        {
            throw new ArgumentException("At least one download request is required.", nameof(requests));
        }

        var now = DateTime.Now;
        var batchId = Guid.NewGuid();
        var title = string.IsNullOrWhiteSpace(titleOverride) ? DeriveBatchTitle(requests) : titleOverride!;
        var batch = new BatchViewModel(batchId, title, now, this);

        foreach (var request in requests)
        {
            var extension = request.Format == DownloadFormat.Mp3 ? ".mp3" : ".mp4";
            var directory = options.OutputRoot;
            if (options.PlaylistSubfolder && !string.IsNullOrWhiteSpace(request.PlaylistTitle))
            {
                directory = Path.Combine(directory, FileNamingService.SanitizeFolderName(request.PlaylistTitle));
            }

            var context = new FileNamingContext(
                request.Title,
                request.Channel,
                request.VideoId,
                DisplayFormatting.QualityShort(request.Format, request.Quality, request.Mp3BitrateKbps),
                request.PlaylistIndex > 0 ? request.PlaylistIndex : null,
                now);
            var baseName = request.Format == DownloadFormat.Mp3
                ? FileNamingService.BuildMp3BaseName(request.Artist, request.Title, request.Channel)
                : FileNamingService.BuildBaseName(options.FilenameTemplate, context);
            baseName = FileNamingService.EnsureUniqueBaseName(directory, baseName, extension, ReservedFor(directory));

            var task = new DownloadTask
            {
                Id = Guid.NewGuid(),
                BatchId = batchId,
                BatchTitle = title,
                VideoId = request.VideoId,
                Url = request.Url,
                Title = request.Title,
                Channel = request.Channel,
                Artist = request.Artist ?? "",
                DurationSeconds = request.DurationSeconds,
                ThumbnailUrl = request.ThumbnailUrl,
                PlaylistTitle = request.PlaylistTitle,
                PlaylistIndex = request.PlaylistIndex,
                Format = request.Format,
                Quality = request.Quality,
                Mp3BitrateKbps = request.Mp3BitrateKbps,
                CodecPreference = options.CodecPreference,
                EmbedThumbnail = options.EmbedThumbnail,
                EmbedMetadata = options.EmbedMetadata,
                OutputDirectory = directory,
                OutputBaseName = baseName,
                Status = DownloadStatus.Queued,
                CreatedAt = now,
            };

            var item = new DownloadItemViewModel(task, this, batch);
            batch.Items.Add(item);
            _all.Add(item);
        }

        batch.Recalculate();
        Batches.Insert(0, batch);
        SaveQueue();
        RaiseState();
        TrySchedule();
        return batch;
    }

    /// <summary>Creates a new one-item batch from a history entry, keeping its format and file name (with a numeric suffix on collision).</summary>
    public BatchViewModel RetryFromHistory(DownloadTask source)
    {
        var now = DateTime.Now;
        var batchId = Guid.NewGuid();
        var title = string.IsNullOrWhiteSpace(source.Title) ? "Повтор загрузки" : source.Title;
        var batch = new BatchViewModel(batchId, title, now, this);
        var directory = string.IsNullOrWhiteSpace(source.OutputDirectory)
            ? _settings.Settings.DefaultOutputFolder
            : source.OutputDirectory;
        var extension = source.Format == DownloadFormat.Mp3 ? ".mp3" : ".mp4";
        var baseName = source.Format == DownloadFormat.Mp3
            ? FileNamingService.BuildMp3BaseName(source.Artist, source.Title, source.Channel)
            : string.IsNullOrWhiteSpace(source.OutputBaseName) ? "video" : source.OutputBaseName;
        baseName = FileNamingService.EnsureUniqueBaseName(directory, baseName, extension, ReservedFor(directory));

        var task = new DownloadTask
        {
            Id = Guid.NewGuid(),
            BatchId = batchId,
            BatchTitle = title,
            VideoId = source.VideoId,
            Url = source.Url,
            Title = source.Title,
            Channel = source.Channel,
            Artist = source.Artist ?? "",
            DurationSeconds = source.DurationSeconds,
            ThumbnailUrl = source.ThumbnailUrl,
            PlaylistTitle = source.PlaylistTitle,
            PlaylistIndex = source.PlaylistIndex,
            Format = source.Format,
            Quality = source.Quality,
            Mp3BitrateKbps = source.Mp3BitrateKbps,
            CodecPreference = source.CodecPreference,
            EmbedThumbnail = source.EmbedThumbnail,
            EmbedMetadata = source.EmbedMetadata,
            OutputDirectory = directory,
            OutputBaseName = baseName,
            Status = DownloadStatus.Queued,
            CreatedAt = now,
        };

        var item = new DownloadItemViewModel(task, this, batch);
        batch.Items.Add(item);
        _all.Add(item);
        batch.Recalculate();
        Batches.Insert(0, batch);
        SaveQueue();
        RaiseState();
        TrySchedule();
        return batch;
    }

    public void CancelItem(DownloadItemViewModel item)
    {
        if (_shuttingDown)
        {
            return;
        }

        var task = item.Task;
        if (task.Status == DownloadStatus.Queued)
        {
            task.Status = DownloadStatus.Canceled;
            task.FinishedAt = DateTime.Now;
            task.ErrorCategory = ErrorCategory.Canceled;
            task.ErrorTitle = null;
            task.ErrorMessage = null;
            task.ErrorTechnical = null;
            _history.AddOrUpdate(AtomicJsonFile.Clone(task));
            item.NotifyAll();
            item.Batch.Recalculate();
            SaveQueue();
            RaiseState();
            NotifyIfFinished(item.Batch);
            TrySchedule();
            return;
        }

        if (task.Status.IsActive())
        {
            item.Cancellation?.Cancel();
        }
    }

    public void RetryItem(DownloadItemViewModel item)
    {
        var task = item.Task;
        if (task.Status is not (DownloadStatus.Failed or DownloadStatus.Canceled or DownloadStatus.Interrupted) || item.IsScheduled)
        {
            return;
        }

        CancelAutoRetry();
        if (task.Format == DownloadFormat.Mp3)
        {
            // Also migrate MP3 names created by older versions / custom templates to "Artist - Title".
            var reserved = ReservedFor(task.OutputDirectory);
            reserved.Remove(task.OutputBaseName);
            var mp3Base = FileNamingService.BuildMp3BaseName(task.Artist, task.Title, task.Channel);
            task.OutputBaseName = FileNamingService.EnsureUniqueBaseName(task.OutputDirectory, mp3Base, ".mp3", reserved);
        }

        ResetForRetry(task);
        item.Batch.Notified = false;
        item.NotifyAll();
        item.Batch.Recalculate();
        SaveQueue();
        RaiseState();
        TrySchedule();
    }

    public void CancelBatch(BatchViewModel batch)
    {
        foreach (var item in batch.Items.ToList())
        {
            CancelItem(item);
        }
    }

    public void RetryFailedInBatch(BatchViewModel batch)
    {
        foreach (var item in batch.Items.ToList())
        {
            if (item.Task.Status is DownloadStatus.Failed or DownloadStatus.Interrupted or DownloadStatus.Canceled)
            {
                RetryItem(item);
            }
        }
    }

    public void ContinueAllInterrupted()
    {
        foreach (var item in _all.ToList())
        {
            if (item.Task.Status == DownloadStatus.Interrupted)
            {
                RetryItem(item);
            }
        }
    }

    public void RetryAllFailed()
    {
        foreach (var item in _all.ToList())
        {
            if (item.Task.Status == DownloadStatus.Failed)
            {
                RetryItem(item);
            }
        }
    }

    /// <summary>Stops the queue: active downloads become Interrupted, queued items wait, auto-retry/pause timers stop.</summary>
    public void StopAll()
    {
        if (_shuttingDown || _stopRequested)
        {
            return;
        }

        StopAutoPause(resetCounter: true);
        CancelAutoRetry();
        _queuePaused = false;
        _stopRequested = true;
        foreach (var item in _all.ToList())
        {
            if (item.Task.Status.IsActive())
            {
                item.Cancellation?.Cancel();
            }
        }

        AppLog.Info("Queue stopped by user; active downloads are being interrupted.");
        RaiseState();
    }

    /// <summary>Resumes a stopped queue: retries Interrupted rows and schedules waiting ones.</summary>
    public void ContinueAfterStop()
    {
        if (_shuttingDown || !_stopRequested)
        {
            return;
        }

        _stopRequested = false;
        _queuePaused = false;
        foreach (var item in _all.ToList())
        {
            if (item.Task.Status == DownloadStatus.Interrupted)
            {
                RetryItem(item);
            }
        }

        AppLog.Info("Queue continued after stop.");
        RaiseState();
        TrySchedule();
        MaybeScheduleAutoRetry();
    }

    /// <summary>Pauses starting NEW downloads; active downloads continue to completion.</summary>
    public void PauseQueue()
    {
        if (_shuttingDown || _stopRequested || _queuePaused)
        {
            return;
        }

        _queuePaused = true;
        CancelAutoRetry();
        AppLog.Info("Queue paused by user (active downloads continue).");
        RaiseState();
    }

    public void ResumeQueue()
    {
        if (_shuttingDown || _stopRequested || !_queuePaused)
        {
            return;
        }

        _queuePaused = false;
        AppLog.Info("Queue resumed by user.");
        RaiseState();
        TrySchedule();
        MaybeScheduleAutoRetry();
    }

    public void ToggleQueuePause()
    {
        if (_queuePaused)
        {
            ResumeQueue();
        }
        else
        {
            PauseQueue();
        }
    }

    /// <summary>Skips the auto-retry countdown and retries recoverable failures immediately.</summary>
    public void RetryAutoNow()
    {
        if (!_autoRetryScheduled)
        {
            return;
        }

        CancelAutoRetry();
        RunAutoRetry();
        RaiseState();
    }

    /// <summary>Removes completed and user-cancelled rows from the queue. History and files stay untouched.</summary>
    public void ClearFinished()
    {
        var removed = _all.RemoveAll(x => x.Task.Status is DownloadStatus.Completed or DownloadStatus.Canceled);
        if (removed == 0)
        {
            return;
        }

        foreach (var batch in Batches.ToList())
        {
            var toRemove = batch.Items.Where(x => x.Task.Status is DownloadStatus.Completed or DownloadStatus.Canceled).ToList();
            foreach (var item in toRemove)
            {
                batch.Items.Remove(item);
            }

            if (batch.Items.Count == 0)
            {
                Batches.Remove(batch);
            }
            else
            {
                batch.Recalculate();
            }
        }

        SaveQueue();
        RaiseState();
    }

    /// <summary>
    /// Removes every row from the Downloads section: queued, active, failed, interrupted and completed.
    /// Active processes are cancelled; history and files on disk are NOT deleted.
    /// </summary>
    public void ClearAll()
    {
        if (_all.Count == 0)
        {
            return;
        }

        StopAutoPause(resetCounter: true);
        CancelAutoRetry();
        _queuePaused = false;
        _stopRequested = false;
        _autoRetryRounds = 0;
        foreach (var batch in Batches)
        {
            batch.Notified = true;
        }

        foreach (var item in _all.ToList())
        {
            item.Batch.Notified = true;
            try
            {
                item.Cancellation?.Cancel();
            }
            catch
            {
                // cancellation must never block clearing the queue
            }
        }

        Batches.Clear();
        _all.Clear();
        AppLog.Info("Queue cleared completely (all rows removed; active downloads cancelled).");
        SaveQueue();
        RaiseState();
    }

    /// <summary>
    /// The default output folder changed because the old one is not writable. Move existing queue items
    /// (including failed ones, so their Retry works) from the old root to the new one, keeping playlist subfolders.
    /// </summary>
    public void RelocateOutputForFolderChange(string oldRoot, string newRoot)
    {
        if (string.IsNullOrWhiteSpace(oldRoot) || string.IsNullOrWhiteSpace(newRoot) ||
            string.Equals(oldRoot, newRoot, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var changed = false;
        foreach (var item in _all)
        {
            var relative = RelativeUnder(item.Task.OutputDirectory, oldRoot);
            if (relative is null)
            {
                continue;
            }

            var newDirectory = relative.Length == 0 ? newRoot : Path.Combine(newRoot, relative);
            var extension = item.Task.Format == DownloadFormat.Mp3 ? ".mp3" : ".mp4";
            item.Task.OutputDirectory = newDirectory;
            var baseName = item.Task.Format == DownloadFormat.Mp3
                ? FileNamingService.BuildMp3BaseName(item.Task.Artist, item.Task.Title, item.Task.Channel)
                : string.IsNullOrWhiteSpace(item.Task.OutputBaseName) ? "video" : item.Task.OutputBaseName;
            item.Task.OutputBaseName = FileNamingService.EnsureUniqueBaseName(
                newDirectory,
                baseName,
                extension,
                ReservedFor(newDirectory));
            item.NotifyAll();
            changed = true;
        }

        if (!changed)
        {
            return;
        }

        AppLog.Info($"Queue output folder relocated from \"{oldRoot}\" to \"{newRoot}\".");
        foreach (var batch in Batches)
        {
            batch.Recalculate();
        }

        SaveQueue();
        RaiseState();
    }

    private static string? RelativeUnder(string? directory, string root)
    {
        if (string.IsNullOrWhiteSpace(directory))
        {
            return null;
        }

        try
        {
            var trimmedRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var trimmedDirectory = Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (trimmedDirectory.Equals(trimmedRoot, StringComparison.OrdinalIgnoreCase))
            {
                return string.Empty;
            }

            var prefix = trimmedRoot + Path.DirectorySeparatorChar;
            return trimmedDirectory.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                ? trimmedDirectory[prefix.Length..]
                : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Stops active processes, marks unfinished work as Interrupted and saves the snapshot. Call once before exit.</summary>
    public async Task ShutdownAsync()
    {
        if (_shuttingDown)
        {
            return;
        }

        _shuttingDown = true;
        CancelAutoRetry();
        foreach (var item in _all.ToList())
        {
            if (item.Task.Status == DownloadStatus.Queued && !item.IsScheduled)
            {
                item.Task.Status = DownloadStatus.Interrupted;
                item.Task.FinishedAt = null;
                item.NotifyAll();
            }

            if (item.Task.Status.IsActive())
            {
                item.Cancellation?.Cancel();
            }
        }

        try
        {
            await Task.WhenAll(_runTasks.ToArray());
        }
        catch (Exception ex)
        {
            AppLog.Error("Waiting for running downloads during shutdown failed.", ex);
        }

        foreach (var batch in Batches)
        {
            batch.Notified = true;
            batch.Recalculate();
        }

        SaveQueue();
        RaiseState();
    }

    public void Dispose()
    {
        _settings.Changed -= OnSettingsChanged;
        _autoPauseTimer.Stop();
        _autoRetryTimer.Stop();
        _shuttingDown = true;
        foreach (var item in _all.ToList())
        {
            item.Cancellation?.Cancel();
        }
    }

    private void OnSettingsChanged(object? sender, EventArgs e)
    {
        _history.Limit = Math.Max(20, _settings.Settings.HistoryLimit);
        if (!_settings.Settings.AutoPauseEnabled)
        {
            StopAutoPause(resetCounter: true);
        }

        TrySchedule();
        RaiseState();
    }

    private void TrySchedule()
    {
        if (_shuttingDown || _autoPauseActive || _queuePaused || _stopRequested)
        {
            return;
        }

        var limit = Math.Clamp(_settings.Settings.ConcurrentDownloads, 1, 4);
        foreach (var item in _all.ToList())
        {
            if (_running >= limit)
            {
                break;
            }

            if (item.IsScheduled || item.Task.Status != DownloadStatus.Queued)
            {
                continue;
            }

            item.IsScheduled = true;
            var cts = new CancellationTokenSource();
            item.Cancellation = cts;
            _running++;
            var run = RunItemAsync(item, cts.Token);
            _runTasks.Add(run);
        }
    }

    private async Task RunItemAsync(DownloadItemViewModel item, CancellationToken token)
    {
        var task = item.Task;
        try
        {
            if (task.Status != DownloadStatus.Queued)
            {
                return;
            }

            task.Status = DownloadStatus.Downloading;
            task.ProgressPercent = -1;
            task.SpeedBytesPerSecond = null;
            task.EtaSeconds = null;
            ClearError(task);
            task.FinishedAt = null;
            task.FinalPath = null;
            item.NotifyAll();
            item.Batch.Recalculate();
            SaveQueue();
            RaiseState();

            var settings = _settings.Settings;
            var tools = _tools.Resolve(settings);
            if (string.IsNullOrEmpty(tools.YtDlpPath))
            {
                Fail(item, ErrorClassifier.MissingTool("yt-dlp", "Установите yt-dlp в разделе «Настройки → Инструменты» и повторите загрузку."));
                return;
            }

            if (string.IsNullOrEmpty(tools.FfmpegPath))
            {
                Fail(item, ErrorClassifier.MissingTool("ffmpeg", "Установите ffmpeg в разделе «Настройки → Инструменты» и повторите загрузку."));
                return;
            }

            try
            {
                Directory.CreateDirectory(task.OutputDirectory);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                Fail(item, new DownloadError(
                    ErrorCategory.Disk,
                    "Не удалось создать папку сохранения",
                    "Проверьте, что путь «" + task.OutputDirectory + "» доступен для записи, и выберите другую папку в настройках.",
                    ex.Message));
                return;
            }

            var job = new DownloadJob(
                task.Url,
                task.Format,
                task.Quality,
                task.Mp3BitrateKbps,
                task.CodecPreference,
                task.OutputDirectory,
                task.OutputBaseName,
                task.EmbedThumbnail,
                task.EmbedMetadata,
                tools.FfmpegPath,
                string.IsNullOrWhiteSpace(settings.CookiesFilePath) ? null : settings.CookiesFilePath);

            task.Attempts++;
            var result = await _client.DownloadAsync(tools, job, line => OnProcessLine(item, line), token);
            if (token.IsCancellationRequested)
            {
                throw new OperationCanceledException(token);
            }

            if (result.ExitCode == 0)
            {
                var finalPath = ResolveFinalPath(task);
                if (finalPath is null)
                {
                    Fail(item, new DownloadError(
                        ErrorCategory.Unknown,
                        "Итоговый файл не найден",
                        "Загрузка завершилась, но файл не обнаружен в папке сохранения. Проверьте папку и журнал приложения."));
                    return;
                }

                task.FinalPath = finalPath;
                try
                {
                    task.FileSizeBytes = new FileInfo(finalPath).Length;
                }
                catch
                {
                    task.FileSizeBytes = null;
                }

                task.ProgressPercent = 100;
                task.SpeedBytesPerSecond = null;
                task.EtaSeconds = null;
                task.Status = DownloadStatus.Completed;
                task.FinishedAt = DateTime.Now;
                ClearError(task);
                _history.AddOrUpdate(AtomicJsonFile.Clone(task));
                AppLog.Info($"Completed: \"{task.Title}\" -> {finalPath}");
            }
            else
            {
                var output = result.StandardOutput + "\n" + result.StandardError;
                var error = ErrorClassifier.Classify(output, result.ExitCode);
                if (error.Category == ErrorCategory.None)
                {
                    error = new DownloadError(
                        ErrorCategory.Unknown,
                        "Не удалось выполнить загрузку",
                        "Проверьте подключение к интернету и повторите попытку. Если ошибка повторяется, обновите yt-dlp в настройках.");
                }

                Fail(item, error);
            }
        }
        catch (OperationCanceledException)
        {
            task.SpeedBytesPerSecond = null;
            task.EtaSeconds = null;
            if (_shuttingDown || _stopRequested)
            {
                task.Status = DownloadStatus.Interrupted;
                task.FinishedAt = null;
                task.ProgressPercent = Math.Max(0, task.ProgressPercent);
                AppLog.Info($"Interrupted by {(_shuttingDown ? "shutdown" : "Stop")}: \"{task.Title}\"");
            }
            else
            {
                task.Status = DownloadStatus.Canceled;
                task.FinishedAt = DateTime.Now;
                task.ErrorCategory = ErrorCategory.Canceled;
                task.ErrorTitle = null;
                task.ErrorMessage = null;
                task.ErrorTechnical = null;
                _history.AddOrUpdate(AtomicJsonFile.Clone(task));
                AppLog.Info($"Canceled by user: \"{task.Title}\"");
            }
        }
        catch (Exception ex)
        {
            AppLog.Error($"Unexpected failure in download task \"{task.Title}\".", ex);
            Fail(item, new DownloadError(
                ErrorCategory.Unknown,
                "Непредвиденная ошибка",
                "Подробности записаны в журнал. Попробуйте повторить загрузку.",
                ex.Message));
        }
        finally
        {
            item.Cancellation?.Dispose();
            item.Cancellation = null;
            item.IsScheduled = false;
            _running = Math.Max(0, _running - 1);
            item.NotifyAll();
            item.Batch.Recalculate();
            SaveQueue();
            RaiseState();
            NotifyIfFinished(item.Batch);
            if (task.Status == DownloadStatus.Completed)
            {
                HandleCompletedForAutoPause();
            }

            TrySchedule();
            MaybeScheduleAutoRetry();
        }
    }

    private void HandleCompletedForAutoPause()
    {
        var settings = _settings.Settings;
        if (!settings.AutoPauseEnabled || _autoPauseActive || _shuttingDown)
        {
            return;
        }

        _completedSinceAutoPause++;
        if (_completedSinceAutoPause < Math.Max(1, settings.AutoPauseEvery))
        {
            return;
        }

        _completedSinceAutoPause = 0;
        _autoPauseUntil = DateTime.Now.AddSeconds(Math.Clamp(settings.AutoPauseSeconds, 10, 300));
        _autoPauseActive = true;
        _autoPauseTimer.Start();
        AppLog.Info($"Auto-pause started: next downloads wait {settings.AutoPauseSeconds} s after {settings.AutoPauseEvery} completed item(s).");
        RaiseState();
    }

    /// <summary>Lets the user skip the remaining cooldown from the queue banner.</summary>
    public void SkipAutoPause()
    {
        if (!_autoPauseActive)
        {
            return;
        }

        StopAutoPause(resetCounter: false);
        AppLog.Info("Auto-pause skipped by the user.");
        RaiseState();
        TrySchedule();
    }

    public void ClearAllWithAutoPauseReset() => ClearAll();

    private void OnAutoPauseTick(object? sender, EventArgs e)
    {
        if (!_autoPauseActive)
        {
            _autoPauseTimer.Stop();
            return;
        }

        if (DateTime.Now >= _autoPauseUntil)
        {
            _autoPauseActive = false;
            _autoPauseTimer.Stop();
            AppLog.Info("Auto-pause finished; resuming the queue.");
            RaiseState();
            TrySchedule();
            MaybeScheduleAutoRetry();
        }
        else
        {
            StateChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void StopAutoPause(bool resetCounter)
    {
        _autoPauseTimer.Stop();
        _autoPauseActive = false;
        if (resetCounter)
        {
            _completedSinceAutoPause = 0;
        }
    }

    private bool IsAutoRetryable(DownloadItemViewModel item) =>
        item.Task.Status == DownloadStatus.Failed && RetryPolicy.IsAutoRetryable(item.Task.ErrorCategory);

    /// <summary>
    /// After the queue becomes idle (no active or queued items), retry recoverable failures after a short delay.
    /// This repeats until they succeed, the user stops/pauses, or only permanent errors remain.
    /// </summary>
    private void MaybeScheduleAutoRetry()
    {
        if (_shuttingDown || _stopRequested || _queuePaused || _autoPauseActive || _autoRetryScheduled)
        {
            return;
        }

        if (_running > 0 || _all.Any(x => x.Task.Status == DownloadStatus.Queued))
        {
            return;
        }

        if (!_all.Any(IsAutoRetryable))
        {
            _autoRetryRounds = 0;
            return;
        }

        _autoRetryAt = DateTime.Now.AddSeconds(AutoRetryDelaySeconds);
        _autoRetryScheduled = true;
        _autoRetryTimer.Start();
        AppLog.Info($"Auto-retry scheduled in {AutoRetryDelaySeconds:0} s for recoverable failed download(s).");
        RaiseState();
    }

    private void CancelAutoRetry()
    {
        _autoRetryTimer.Stop();
        _autoRetryScheduled = false;
    }

    private void OnAutoRetryTick(object? sender, EventArgs e)
    {
        if (!_autoRetryScheduled)
        {
            _autoRetryTimer.Stop();
            return;
        }

        if (DateTime.Now < _autoRetryAt)
        {
            StateChanged?.Invoke(this, EventArgs.Empty);
            return;
        }

        CancelAutoRetry();
        RunAutoRetry();
        RaiseState();
    }

    private void RunAutoRetry()
    {
        if (_shuttingDown || _stopRequested || _queuePaused || _autoPauseActive ||
            _running > 0 || _all.Any(x => x.Task.Status == DownloadStatus.Queued))
        {
            MaybeScheduleAutoRetry();
            return;
        }

        var targets = _all.Where(IsAutoRetryable).ToList();
        if (targets.Count == 0)
        {
            _autoRetryRounds = 0;
            return;
        }

        _autoRetryRounds++;
        AppLog.Info($"Auto-retry round {_autoRetryRounds}: retrying {targets.Count} failed download(s).");
        foreach (var item in targets)
        {
            RetryItem(item);
        }
    }

    private void OnProcessLine(DownloadItemViewModel item, string line)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            ApplyProcessLine(item, line);
            return;
        }

        try
        {
            if (!dispatcher.HasShutdownStarted)
            {
                dispatcher.Invoke(() => ApplyProcessLine(item, line));
            }
        }
        catch (TaskCanceledException)
        {
            // dispatcher is shutting down
        }
        catch (Exception ex)
        {
            AppLog.Error("Failed to apply a yt-dlp progress line.", ex);
        }
    }

    private void ApplyProcessLine(DownloadItemViewModel item, string line)
    {
        var task = item.Task;
        if (task.Status is DownloadStatus.Completed or DownloadStatus.Failed or DownloadStatus.Canceled or DownloadStatus.Interrupted)
        {
            return;
        }

        var finalPath = ProgressParser.TryParseFinalFile(line);
        if (finalPath is not null)
        {
            task.FinalPath = finalPath;
            item.NotifyAll();
            return;
        }

        if (!ProgressParser.TryParse(line, out var progress))
        {
            return;
        }

        if (progress.Status.Equals("finished", StringComparison.OrdinalIgnoreCase))
        {
            task.Status = DownloadStatus.Processing;
            task.ProgressPercent = 100;
            task.SpeedBytesPerSecond = null;
            task.EtaSeconds = null;
        }
        else if (progress.Status.Contains("download", StringComparison.OrdinalIgnoreCase))
        {
            if (task.Status == DownloadStatus.Processing)
            {
                return;
            }

            task.Status = DownloadStatus.Downloading;
            task.ProgressPercent = progress.Percent ?? -1;
            task.SpeedBytesPerSecond = progress.SpeedBytesPerSecond;
            task.EtaSeconds = progress.EtaSeconds;
        }
        else
        {
            return;
        }

        item.NotifyAll();
        item.Batch.Recalculate();
        RaiseState(refreshCommands: false);
    }

    private void Fail(DownloadItemViewModel item, DownloadError error)
    {
        var task = item.Task;
        task.Status = DownloadStatus.Failed;
        task.ErrorCategory = error.Category;
        task.ErrorTitle = error.Title;
        task.ErrorMessage = error.Message;
        task.ErrorTechnical = error.Technical;
        task.SpeedBytesPerSecond = null;
        task.EtaSeconds = null;
        task.FinishedAt = DateTime.Now;
        if (task.ProgressPercent < 0)
        {
            task.ProgressPercent = 0;
        }

        AppLog.Warn($"Task failed: \"{task.Title}\" | {error.Category} | {error.Title} | {error.Technical}");
        _history.AddOrUpdate(AtomicJsonFile.Clone(task));
    }

    private void NotifyIfFinished(BatchViewModel batch)
    {
        if (batch.Notified || batch.Items.Count == 0)
        {
            return;
        }

        if (batch.Items.All(x => x.Task.Status.IsTerminal()))
        {
            batch.Notified = true;
            BatchFinished?.Invoke(this, new BatchFinishedEventArgs(batch));
        }
    }

    private void RestoreFromDisk()
    {
        try
        {
            var loaded = _queueState.Load();
            if (loaded.Count == 0)
            {
                return;
            }

            var groups = new List<(Guid Key, List<DownloadTask> Tasks)>();
            foreach (var task in loaded)
            {
                var key = task.BatchId == Guid.Empty ? task.Id : task.BatchId;
                if (key == Guid.Empty)
                {
                    key = Guid.NewGuid();
                }

                var group = groups.FirstOrDefault(g => g.Key == key);
                if (group.Tasks is null)
                {
                    group = (key, new List<DownloadTask>());
                    groups.Add(group);
                }

                group.Tasks.Add(task);
            }

            foreach (var (key, tasks) in groups)
            {
                var ordered = tasks.OrderBy(t => t.CreatedAt).ToList();
                var createdAt = ordered[0].CreatedAt == default ? DateTime.Now : ordered[0].CreatedAt;
                var title = string.IsNullOrWhiteSpace(ordered[0].BatchTitle) ? "Прерванная загрузка" : ordered[0].BatchTitle;
                var batch = new BatchViewModel(key, title, createdAt, this) { Notified = true };
                foreach (var raw in ordered)
                {
                    var task = AtomicJsonFile.Clone(raw);
                    if (task.Id == Guid.Empty)
                    {
                        task.Id = Guid.NewGuid();
                    }

                    task.BatchId = key;
                    task.SpeedBytesPerSecond = null;
                    task.EtaSeconds = null;
                    if (task.Status != DownloadStatus.Failed)
                    {
                        task.Status = DownloadStatus.Interrupted;
                        task.FinishedAt = null;
                        ClearError(task);
                        task.ProgressPercent = Math.Max(0, task.ProgressPercent);
                    }

                    if (string.IsNullOrWhiteSpace(task.OutputDirectory))
                    {
                        task.OutputDirectory = _settings.Settings.DefaultOutputFolder;
                    }

                    if (string.IsNullOrWhiteSpace(task.OutputBaseName))
                    {
                        task.OutputBaseName = "video";
                    }

                    if (string.IsNullOrWhiteSpace(task.Title))
                    {
                        task.Title = "Без названия";
                    }

                    if (string.IsNullOrWhiteSpace(task.Url))
                    {
                        continue;
                    }

                    ReserveExisting(task.OutputDirectory, task.OutputBaseName);
                    var item = new DownloadItemViewModel(task, this, batch);
                    batch.Items.Add(item);
                    _all.Add(item);
                }

                if (batch.Items.Count > 0)
                {
                    batch.Recalculate();
                    Batches.Add(batch);
                    AppLog.Info($"Restored batch \"{batch.Title}\" with {batch.Items.Count} item(s).");
                }
            }
        }
        catch (Exception ex)
        {
            AppLog.Error("Failed to restore the queue.", ex);
        }
    }

    private void SaveQueue()
    {
        try
        {
            var snapshot = _all
                .Where(x => x.Task.Status is not (DownloadStatus.Completed or DownloadStatus.Canceled))
                .Select(x => AtomicJsonFile.Clone(x.Task))
                .ToList();
            _queueState.Save(snapshot);
        }
        catch (Exception ex)
        {
            AppLog.Error("Failed to create a queue snapshot.", ex);
        }
    }

    private void RaiseState(bool refreshCommands = true)
    {
        StateChanged?.Invoke(this, EventArgs.Empty);
        if (refreshCommands)
        {
            CommandManager.InvalidateRequerySuggested();
        }
    }

    private HashSet<string> ReservedFor(string directory)
    {
        string key;
        try
        {
            key = Path.GetFullPath(directory);
        }
        catch
        {
            key = directory;
        }

        if (!_reservedByDirectory.TryGetValue(key, out var set))
        {
            set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            _reservedByDirectory[key] = set;
        }

        return set;
    }

    private void ReserveExisting(string directory, string baseName)
    {
        if (!string.IsNullOrWhiteSpace(directory) && !string.IsNullOrWhiteSpace(baseName))
        {
            ReservedFor(directory).Add(baseName);
        }
    }

    private static void ResetForRetry(DownloadTask task)
    {
        task.Status = DownloadStatus.Queued;
        task.ProgressPercent = 0;
        task.SpeedBytesPerSecond = null;
        task.EtaSeconds = null;
        task.FinishedAt = null;
        task.FinalPath = null;
        task.FileSizeBytes = null;
        ClearError(task);
    }

    private static void ClearError(DownloadTask task)
    {
        task.ErrorCategory = ErrorCategory.None;
        task.ErrorTitle = null;
        task.ErrorMessage = null;
        task.ErrorTechnical = null;
    }

    private static string DeriveBatchTitle(IReadOnlyList<DownloadRequest> requests)
    {
        var playlistTitles = requests
            .Select(r => r.PlaylistTitle)
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (playlistTitles.Count == 1 && requests.All(r => !string.IsNullOrWhiteSpace(r.PlaylistTitle)))
        {
            return playlistTitles[0]!;
        }

        if (requests.Count == 1)
        {
            return string.IsNullOrWhiteSpace(requests[0].Title) ? "Видео" : requests[0].Title;
        }

        return $"Пакет · {DisplayFormatting.FormatCount(requests.Count, "видео", "видео", "видео")}";
    }

    private static string? ResolveFinalPath(DownloadTask task)
    {
        if (!string.IsNullOrWhiteSpace(task.FinalPath) && File.Exists(task.FinalPath))
        {
            return task.FinalPath;
        }

        try
        {
            if (!Directory.Exists(task.OutputDirectory))
            {
                return null;
            }

            var extension = task.Format == DownloadFormat.Mp3 ? ".mp3" : ".mp4";
            var expected = Path.Combine(task.OutputDirectory, task.OutputBaseName + extension);
            if (File.Exists(expected))
            {
                return expected;
            }

            foreach (var file in Directory.EnumerateFiles(task.OutputDirectory))
            {
                var fileName = Path.GetFileName(file);
                if (!fileName.StartsWith(task.OutputBaseName, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (fileName.EndsWith(".part", StringComparison.OrdinalIgnoreCase) ||
                    fileName.EndsWith(".ytdl", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var fileExtension = Path.GetExtension(file);
                if (fileExtension.Equals(".mp3", StringComparison.OrdinalIgnoreCase) ||
                    fileExtension.Equals(".mp4", StringComparison.OrdinalIgnoreCase))
                {
                    return file;
                }
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("Could not locate the finished file: " + ex.Message);
        }

        return null;
    }
}
