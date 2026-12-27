using System;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Windows.Input;
using YoutubeDownloader.App.Mvvm;
using YoutubeDownloader.App.Services;
using YoutubeDownloader.Core.Models;

namespace YoutubeDownloader.App.ViewModels;

/// <summary>A group of videos added in one action, with aggregate counters and bulk actions.</summary>
public sealed class BatchViewModel : ObservableObject
{
    private bool _isExpanded = true;

    public BatchViewModel(Guid id, string title, DateTime createdAt, DownloadManager manager)
    {
        Id = id;
        Title = title;
        CreatedAt = createdAt;
        Manager = manager;
        CancelAllCommand = new RelayCommand(() => Manager.CancelBatch(this), () => CanCancelAll);
        RetryFailedCommand = new RelayCommand(() => Manager.RetryFailedInBatch(this), () => CanRetryFailed);
        ToggleExpandCommand = new RelayCommand(() => IsExpanded = !IsExpanded);
    }

    public Guid Id { get; }
    public string Title { get; }
    public DateTime CreatedAt { get; }
    public DownloadManager Manager { get; }
    public ObservableCollection<DownloadItemViewModel> Items { get; } = new();
    public ICommand CancelAllCommand { get; }
    public ICommand RetryFailedCommand { get; }
    public ICommand ToggleExpandCommand { get; }

    /// <summary>Set once a "batch finished" notification has been raised; reset when an item is retried.</summary>
    internal bool Notified { get; set; }

    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (SetProperty(ref _isExpanded, value))
            {
                OnPropertyChanged(nameof(ExpandGlyph));
            }
        }
    }

    public string ExpandGlyph => _isExpanded ? "\uE70E" : "\uE70D";

    public string TimeText => CreatedAt.ToString("d MMM, HH:mm", CultureInfo.GetCultureInfo("ru-RU"));

    public int Total => Items.Count;
    public int CompletedCount => Items.Count(x => x.Task.Status == DownloadStatus.Completed);
    public int FailedCount => Items.Count(x => x.Task.Status == DownloadStatus.Failed);
    public int InterruptedCount => Items.Count(x => x.Task.Status == DownloadStatus.Interrupted);
    public int CanceledCount => Items.Count(x => x.Task.Status == DownloadStatus.Canceled);
    public int ActiveCount => Items.Count(x => x.Task.Status.IsActive());
    public int TerminalCount => Items.Count(x => x.Task.Status.IsTerminal());
    public bool IsTerminal => Total > 0 && Items.All(x => x.Task.Status.IsTerminal());
    public bool HasFailures => FailedCount > 0;
    public bool HasInterrupted => InterruptedCount > 0;
    public bool CanCancelAll => ActiveCount > 0;
    public bool CanRetryFailed => FailedCount + InterruptedCount > 0 && !Items.Any(x => x.IsScheduled);
    public bool HasActive => ActiveCount > 0;
    public bool IsAllCompleted => Total > 0 && CompletedCount == Total;
    public bool HasProblems => FailedCount + InterruptedCount + CanceledCount > 0;

    public double ProgressPercent
    {
        get
        {
            if (Total == 0)
            {
                return 0;
            }

            double sum = 0;
            foreach (var item in Items)
            {
                sum += item.Task.Status switch
                {
                    DownloadStatus.Completed => 100,
                    DownloadStatus.Downloading or DownloadStatus.Processing => Math.Clamp(item.Task.ProgressPercent, 0, 100),
                    _ => 0,
                };
            }

            return sum / Total;
        }
    }

    public string SummaryText
    {
        get
        {
            if (Total == 0)
            {
                return "";
            }

            if (IsTerminal && !HasProblems)
            {
                return $"Готово · {Total} из {Total}";
            }

            var parts = new System.Collections.Generic.List<string> { $"{TerminalCount} из {Total}" };
            if (ActiveCount > 0)
            {
                parts.Add($"{ActiveCount} в работе");
            }

            if (FailedCount > 0)
            {
                parts.Add($"{FailedCount} с ошибкой");
            }

            if (InterruptedCount > 0)
            {
                parts.Add($"{InterruptedCount} прервано");
            }

            if (CanceledCount > 0)
            {
                parts.Add($"{CanceledCount} отменено");
            }

            return string.Join(" · ", parts);
        }
    }

    public void Recalculate() => NotifyAll();
}
