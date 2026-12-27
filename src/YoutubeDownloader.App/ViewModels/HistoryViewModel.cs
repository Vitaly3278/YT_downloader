using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Data;
using System.Windows.Input;
using YoutubeDownloader.App.Dialogs;
using YoutubeDownloader.App.Mvvm;
using YoutubeDownloader.App.Services;
using YoutubeDownloader.Core.Formatting;
using YoutubeDownloader.Core.Models;
using YoutubeDownloader.Infrastructure.Storage;

namespace YoutubeDownloader.App.ViewModels;

public sealed class HistoryItemViewModel : ObservableObject
{
    private readonly Action<DownloadTask> _retry;
    private readonly Action<Guid> _remove;

    public HistoryItemViewModel(DownloadTask task, Action<DownloadTask> retry, Action<Guid> remove)
    {
        Task = task;
        _retry = retry;
        _remove = remove;
        RetryCommand = new RelayCommand(() => _retry(Task));
        RemoveCommand = new RelayCommand(() => _remove(Task.Id));
        OpenFileCommand = new RelayCommand(OpenFile, () => CanOpenFile);
        OpenFolderCommand = new RelayCommand(OpenFolder, () => CanOpenFolder);
    }

    public DownloadTask Task { get; }
    public ICommand RetryCommand { get; }
    public ICommand RemoveCommand { get; }
    public ICommand OpenFileCommand { get; }
    public ICommand OpenFolderCommand { get; }

    public string Title => Task.Title;
    public string Channel => Task.Channel;
    public bool IsMp3 => Task.Format == DownloadFormat.Mp3;
    public string BadgeText => DisplayFormatting.BadgeLabel(Task.Format, Task.Quality, Task.Mp3BitrateKbps);
    public DownloadStatus Status => Task.Status;
    public bool IsFailed => Task.Status is DownloadStatus.Failed or DownloadStatus.Interrupted;
    public bool IsCompleted => Task.Status == DownloadStatus.Completed;

    public string StatusText => Task.Status switch
    {
        DownloadStatus.Completed => "Готово",
        DownloadStatus.Failed => string.IsNullOrWhiteSpace(Task.ErrorTitle) ? "Ошибка" : Task.ErrorTitle!,
        DownloadStatus.Canceled => "Отменено",
        DownloadStatus.Interrupted => "Прервано",
        _ => Task.Status.ToString(),
    };

    public string StatusGlyph => Task.Status switch
    {
        DownloadStatus.Completed => "\uE73E",
        DownloadStatus.Failed => "\uE783",
        DownloadStatus.Canceled => "\uE711",
        DownloadStatus.Interrupted => "\uE7BA",
        _ => "\uE81C",
    };

    public string FinishedAtText
    {
        get
        {
            var time = Task.FinishedAt ?? Task.CreatedAt;
            var today = DateTime.Today;
            var timePart = time.ToString("HH:mm", CultureInfo.InvariantCulture);
            if (time.Date == today)
            {
                return "Сегодня, " + timePart;
            }

            return time.Year == today.Year
                ? time.ToString("d MMM, HH:mm", CultureInfo.GetCultureInfo("ru-RU"))
                : time.ToString("d MMM yyyy, HH:mm", CultureInfo.GetCultureInfo("ru-RU"));
        }
    }

    public string DetailsText => Task.Status switch
    {
        DownloadStatus.Completed => Task.FileSizeBytes is > 0 ? DisplayFormatting.FormatBytes(Task.FileSizeBytes.Value) : "",
        DownloadStatus.Failed => Task.ErrorMessage ?? "",
        DownloadStatus.Canceled => "Загрузка была отменена.",
        DownloadStatus.Interrupted => "Загрузка была прервана при закрытии приложения.",
        _ => "",
    };

    public bool HasDetails => !string.IsNullOrWhiteSpace(DetailsText);
    public bool CanOpenFile => Task.Status == DownloadStatus.Completed &&
                               !string.IsNullOrWhiteSpace(Task.FinalPath) &&
                               File.Exists(Task.FinalPath);

    public bool CanOpenFolder => !string.IsNullOrWhiteSpace(Task.OutputDirectory) && Directory.Exists(Task.OutputDirectory);
    public string OutputDirectory => Task.OutputDirectory;

    private void OpenFile() => ShellOpen.OpenFile(Task.FinalPath);

    private void OpenFolder() =>
        ShellOpen.OpenFolder(Task.OutputDirectory, Task.Status == DownloadStatus.Completed ? Task.FinalPath : null);
}

public sealed class HistoryViewModel : ObservableObject
{
    private readonly HistoryStore _history;
    private readonly DownloadManager _manager;
    private readonly IDialogService _dialogs;
    private string _searchText = "";
    private OptionItem<string> _selectedFilter;

    public HistoryViewModel(HistoryStore history, DownloadManager manager, IDialogService dialogs)
    {
        _history = history;
        _manager = manager;
        _dialogs = dialogs;
        FilterOptions = new[]
        {
            new OptionItem<string>("all", "Все"),
            new OptionItem<string>("completed", "Завершённые"),
            new OptionItem<string>("failed", "С ошибкой"),
            new OptionItem<string>("canceled", "Отменённые"),
        };
        _selectedFilter = FilterOptions[0];
        ItemsView = CollectionViewSource.GetDefaultView(Items);
        ItemsView.Filter = FilterItem;
        ClearHistoryCommand = new RelayCommand(ClearHistory, () => Items.Count > 0);
        _history.Changed += (_, _) => Reload();
        Reload();
    }

    public ObservableCollection<HistoryItemViewModel> Items { get; } = new();
    public ICollectionView ItemsView { get; }
    public IReadOnlyList<OptionItem<string>> FilterOptions { get; }
    public ICommand ClearHistoryCommand { get; }

    /// <summary>Raised after a history entry was turned into a new queue batch.</summary>
    public event EventHandler? RetryEnqueued;

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value ?? ""))
            {
                RefreshFilter();
            }
        }
    }

    public OptionItem<string> SelectedFilter
    {
        get => _selectedFilter;
        set
        {
            if (value is not null && SetProperty(ref _selectedFilter, value))
            {
                RefreshFilter();
            }
        }
    }

    public bool IsEmpty => Items.Count == 0;
    public bool HasItems => Items.Count > 0;
    public bool IsFilteredEmpty => Items.Count > 0 && !ItemsView.Cast<object>().Any();
    public string EmptyTitle => IsEmpty ? "История пока пуста" : "Ничего не найдено";
    public string EmptySubtitle => IsEmpty
        ? "Здесь появятся завершённые и неудавшиеся загрузки. Скачайте что-нибудь на вкладке «Новая загрузка»."
        : "Попробуйте изменить поисковый запрос или выбрать другой фильтр.";

    public int TotalCount => Items.Count;
    public int CompletedCount => Items.Count(x => x.Task.Status == DownloadStatus.Completed);
    public int ProblemCount => Items.Count(x => x.Task.Status is DownloadStatus.Failed or DownloadStatus.Interrupted);
    public string SummaryText => IsEmpty ? "" : $"Всего: {TotalCount} · завершено: {CompletedCount} · с ошибкой: {ProblemCount}";

    private void Reload()
    {
        Items.Clear();
        foreach (var task in _history.GetAll())
        {
            Items.Add(new HistoryItemViewModel(task, RetryTask, RemoveTask));
        }

        ItemsView.Refresh();
        NotifyAll();
    }

    private void RefreshFilter()
    {
        ItemsView.Refresh();
        NotifyAll();
    }

    private bool FilterItem(object obj)
    {
        if (obj is not HistoryItemViewModel item)
        {
            return false;
        }

        var statusOk = _selectedFilter.Value switch
        {
            "completed" => item.Task.Status == DownloadStatus.Completed,
            "failed" => item.Task.Status is DownloadStatus.Failed or DownloadStatus.Interrupted,
            "canceled" => item.Task.Status == DownloadStatus.Canceled,
            _ => true,
        };
        if (!statusOk)
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(_searchText))
        {
            return true;
        }

        return item.Title.Contains(_searchText.Trim(), StringComparison.OrdinalIgnoreCase) ||
               item.Channel.Contains(_searchText.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    private void RetryTask(DownloadTask task)
    {
        _manager.RetryFromHistory(task);
        RetryEnqueued?.Invoke(this, EventArgs.Empty);
    }

    private void RemoveTask(Guid id) => _history.Remove(id);

    private void ClearHistory()
    {
        var result = _dialogs.ShowChoice(
            "Очистить историю?",
            "Записи о загрузках будут удалены из истории. Скачанные файлы останутся на диске без изменений.",
            "Очистить историю",
            secondaryText: null,
            cancelText: "Отмена");
        if (result == DialogChoice.Primary)
        {
            _history.Clear();
        }
    }
}

