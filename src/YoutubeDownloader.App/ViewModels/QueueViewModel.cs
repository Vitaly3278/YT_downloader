using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows.Input;
using YoutubeDownloader.App.Dialogs;
using YoutubeDownloader.App.Mvvm;
using YoutubeDownloader.App.Services;
using YoutubeDownloader.Core.Models;

namespace YoutubeDownloader.App.ViewModels;

public sealed class QueueViewModel : ObservableObject
{
    private readonly DownloadManager _manager;
    private readonly IDialogService _dialogs;

    public QueueViewModel(DownloadManager manager, IDialogService dialogs)
    {
        _manager = manager;
        _dialogs = dialogs;
        _manager.StateChanged += (_, _) => NotifyAll();
        ContinueAllCommand = new RelayCommand(() => _manager.ContinueAllInterrupted(), () => HasInterrupted);
        RetryAllFailedCommand = new RelayCommand(() => _manager.RetryAllFailed(), () => HasFailed);
        ClearFinishedCommand = new RelayCommand(() => _manager.ClearFinished(), () => HasFinishedRows);
        ClearAllCommand = new RelayCommand(ClearAll, () => !IsEmpty);
        SkipAutoPauseCommand = new RelayCommand(() => _manager.SkipAutoPause(), () => IsAutoPaused);
        StopAllCommand = new RelayCommand(
            () =>
            {
                if (_manager.IsStopped)
                {
                    _manager.ContinueAfterStop();
                }
                else
                {
                    _manager.StopAll();
                }
            },
            () => CanStopAll);
        TogglePauseCommand = new RelayCommand(() => _manager.ToggleQueuePause(), () => CanPauseQueue);
        RetryNowCommand = new RelayCommand(() => _manager.RetryAutoNow(), () => IsAutoRetryScheduled);
    }

    public ObservableCollection<BatchViewModel> Batches => _manager.Batches;
    public ICommand ContinueAllCommand { get; }
    public ICommand RetryAllFailedCommand { get; }
    public ICommand ClearFinishedCommand { get; }
    public ICommand ClearAllCommand { get; }
    public ICommand SkipAutoPauseCommand { get; }
    public ICommand StopAllCommand { get; }
    public ICommand TogglePauseCommand { get; }
    public ICommand RetryNowCommand { get; }

    public bool IsEmpty => _manager.Batches.Count == 0;
    public int ActiveCount => _manager.ActiveCount;
    public int QueuedCount => _manager.QueuedCount;
    public int InterruptedCount => _manager.InterruptedCount;
    public int FailedCount => _manager.FailedCount;
    public int CompletedCount => _manager.CompletedCount;
    public int CanceledCount => _manager.CanceledCount;
    public bool HasInterrupted => InterruptedCount > 0;
    public bool HasFailed => FailedCount > 0;
    public bool HasFinishedRows => CompletedCount + CanceledCount > 0;
    public bool HasActiveWork => _manager.HasActiveWork;
    public bool IsStopped => _manager.IsStopped;
    public bool IsQueuePaused => _manager.IsQueuePaused;
    public bool IsAutoRetryScheduled => _manager.IsAutoRetryScheduled;
    public string AutoRetryText => _manager.AutoRetryText;
    public bool HasPendingWork => ActiveCount > 0 || QueuedCount > 0;
    public bool CanStopAll => IsStopped || HasPendingWork || IsAutoRetryScheduled;
    public bool CanPauseQueue => !IsStopped && (HasPendingWork || IsQueuePaused);
    public bool ShowPausedBanner => IsQueuePaused && !IsStopped;
    public bool ShowContinueAll => HasInterrupted && !IsStopped;
    public string StopButtonText => IsStopped ? "Продолжить" : "Стоп";
    public string StopButtonGlyph => IsStopped ? "\uE768" : "\uE71A";
    public string PauseButtonText => IsQueuePaused ? "Снять паузу" : "Пауза загрузок";
    public string PauseButtonGlyph => IsQueuePaused ? "\uE768" : "\uE769";
    public bool IsAutoPaused => _manager.IsAutoPaused;
    public string AutoPauseText => _manager.AutoPauseText;
    public int AutoPauseSecondsRemaining => _manager.AutoPauseSecondsRemaining;
    public bool IsAllDone => !IsEmpty && !HasActiveWork && !HasInterrupted && !HasFailed;
    public double OverallProgressPercent => _manager.OverallProgressPercent;
    public double OverallProgressFraction => Math.Clamp(OverallProgressPercent / 100.0, 0, 1);

    private void ClearAll()
    {
        var choice = _dialogs.ShowChoice(
            "Очистить все загрузки?",
            "Будут удалены все записи из раздела «Загрузки»: активные, завершённые, отменённые и ошибочные. Активные загрузки будут отменены. История и уже скачанные файлы сохранятся.",
            "Очистить всё",
            secondaryText: null,
            cancelText: "Отмена");
        if (choice == DialogChoice.Primary)
        {
            _manager.ClearAll();
        }
    }

    public string SummaryText
    {
        get
        {
            if (IsEmpty)
            {
                return "";
            }

            var parts = new System.Collections.Generic.List<string>();
            if (ActiveCount > 0)
            {
                parts.Add($"В очереди и работе: {ActiveCount}");
            }

            if (IsStopped)
            {
                parts.Add("Остановлено");
            }
            else if (IsQueuePaused)
            {
                parts.Add("Пауза");
            }

            if (IsAutoRetryScheduled)
            {
                parts.Add("Автоповтор ошибок");
            }

            if (CompletedCount > 0)
            {
                parts.Add($"Готово: {CompletedCount}");
            }

            if (FailedCount > 0)
            {
                parts.Add($"С ошибкой: {FailedCount}");
            }

            if (InterruptedCount > 0)
            {
                parts.Add($"Прервано: {InterruptedCount}");
            }

            if (CanceledCount > 0)
            {
                parts.Add($"Отменено: {CanceledCount}");
            }

            return string.Join(" · ", parts);
        }
    }
}
