using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Windows.Input;
using YoutubeDownloader.App.Mvvm;
using YoutubeDownloader.App.Services;
using YoutubeDownloader.Core.Formatting;
using YoutubeDownloader.Core.Models;

namespace YoutubeDownloader.App.ViewModels;

/// <summary>A single row in the download queue. All display properties are computed from the task, so one NotifyAll refreshes the row.</summary>
public sealed class DownloadItemViewModel : ObservableObject
{
    public DownloadItemViewModel(DownloadTask task, DownloadManager manager, BatchViewModel batch)
    {
        Task = task;
        Manager = manager;
        Batch = batch;
        CancelCommand = new RelayCommand(() => Manager.CancelItem(this), () => CanCancel);
        RetryCommand = new RelayCommand(() => Manager.RetryItem(this), () => CanRetry);
        OpenFileCommand = new RelayCommand(OpenFile, () => CanOpenFile);
        OpenFolderCommand = new RelayCommand(OpenFolder, () => CanOpenFolder);
    }

    public DownloadTask Task { get; }
    public DownloadManager Manager { get; }
    public BatchViewModel Batch { get; }

    internal CancellationTokenSource? Cancellation { get; set; }
    internal bool IsScheduled { get; set; }

    public ICommand CancelCommand { get; }
    public ICommand RetryCommand { get; }
    public ICommand OpenFileCommand { get; }
    public ICommand OpenFolderCommand { get; }

    public string Title => Task.Title;
    public string Channel => Task.Channel;
    public string ThumbnailUrl => Task.ThumbnailUrl;
    public bool HasThumbnail => !string.IsNullOrWhiteSpace(Task.ThumbnailUrl);
    public bool IsMp3 => Task.Format == DownloadFormat.Mp3;
    public string FormatShort => DisplayFormatting.FormatName(Task.Format);
    public string FormatBadgeText => DisplayFormatting.BadgeLabel(Task.Format, Task.Quality, Task.Mp3BitrateKbps);
    public string DurationText => Task.DurationSeconds > 0 ? DisplayFormatting.FormatDurationClock(Task.DurationSeconds) : "";
    public bool HasDuration => Task.DurationSeconds > 0;

    public DownloadStatus Status => Task.Status;
    public bool IsActive => Task.Status.IsActive();
    public bool CanCancel => IsActive;
    public bool CanRetry => Task.Status is DownloadStatus.Failed or DownloadStatus.Canceled or DownloadStatus.Interrupted;
    public bool CanOpenFile => Task.Status == DownloadStatus.Completed &&
                               !string.IsNullOrWhiteSpace(Task.FinalPath) &&
                               File.Exists(Task.FinalPath);

    public bool CanOpenFolder => Task.Status is DownloadStatus.Completed or DownloadStatus.Failed or DownloadStatus.Interrupted &&
                                !string.IsNullOrWhiteSpace(Task.OutputDirectory) &&
                                Directory.Exists(Task.OutputDirectory);

    public string RetryLabel => Task.Status == DownloadStatus.Interrupted ? "Продолжить" : "Повторить";

    public string StatusText => Task.Status switch
    {
        DownloadStatus.Queued => "В очереди",
        DownloadStatus.Downloading => Task.ProgressPercent >= 0 ? $"Скачивание · {Task.ProgressPercent:0}%" : "Скачивание…",
        DownloadStatus.Processing => "Обработка…",
        DownloadStatus.Completed => "Готово",
        DownloadStatus.Failed => string.IsNullOrWhiteSpace(Task.ErrorTitle) ? "Ошибка" : Task.ErrorTitle!,
        DownloadStatus.Canceled => "Отменено",
        DownloadStatus.Interrupted => "Прервано",
        _ => "",
    };

    public string StatusGlyph => Task.Status switch
    {
        DownloadStatus.Queued => "\uE81C",
        DownloadStatus.Downloading => "\uE896",
        DownloadStatus.Processing => "\uE895",
        DownloadStatus.Completed => "\uE73E",
        DownloadStatus.Failed => "\uE783",
        DownloadStatus.Canceled => "\uE711",
        DownloadStatus.Interrupted => "\uE7BA",
        _ => "\uE946",
    };

    public bool ShowProgress => Task.Status is DownloadStatus.Downloading or DownloadStatus.Processing or DownloadStatus.Completed;
    public double ProgressValue => Task.Status == DownloadStatus.Completed ? 100 : Math.Clamp(Task.ProgressPercent, 0, 100);
    public bool IsIndeterminate => Task.Status == DownloadStatus.Downloading && Task.ProgressPercent < 0;

    public string SpeedEtaText
    {
        get
        {
            if (Task.Status != DownloadStatus.Downloading)
            {
                return "";
            }

            var parts = new List<string>();
            if (Task.SpeedBytesPerSecond is > 0)
            {
                parts.Add(DisplayFormatting.FormatSpeed(Task.SpeedBytesPerSecond));
            }

            if (Task.EtaSeconds is > 0)
            {
                parts.Add("осталось " + DisplayFormatting.FormatEta(Task.EtaSeconds));
            }

            return string.Join(" · ", parts);
        }
    }

    public string DetailsText => Task.Status switch
    {
        DownloadStatus.Downloading => SpeedEtaText,
        DownloadStatus.Processing => "Склеиваю потоки или конвертирую файл…",
        DownloadStatus.Completed => Task.FileSizeBytes is > 0 ? DisplayFormatting.FormatBytes(Task.FileSizeBytes.Value) : "",
        DownloadStatus.Failed => Task.ErrorMessage ?? "",
        DownloadStatus.Interrupted => "Загрузка была прервана. Нажмите «Продолжить».",
        DownloadStatus.Canceled => "Загрузка отменена пользователем.",
        _ => "",
    };

    public bool HasDetails => !string.IsNullOrWhiteSpace(DetailsText);
    public bool IsFailed => Task.Status == DownloadStatus.Failed;
    public bool IsCompleted => Task.Status == DownloadStatus.Completed;
    public bool IsInterrupted => Task.Status == DownloadStatus.Interrupted;
    public string AttemptsText => Task.Attempts > 1 && IsActive ? $"Попытка {Task.Attempts}" : "";
    public string OutputDirectory => Task.OutputDirectory;

    private void OpenFile()
    {
        if (CanOpenFile)
        {
            ShellOpen.OpenFile(Task.FinalPath);
        }
    }

    private void OpenFolder() =>
        ShellOpen.OpenFolder(Task.OutputDirectory, Task.Status == DownloadStatus.Completed ? Task.FinalPath : null);
}
