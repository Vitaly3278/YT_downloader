using System;
using System.Threading.Tasks;
using System.Windows.Input;
using System.Windows.Shell;
using YoutubeDownloader.App.Mvvm;
using YoutubeDownloader.App.Services;
using YoutubeDownloader.Infrastructure.Logging;
using YoutubeDownloader.Infrastructure.Storage;
using YoutubeDownloader.Infrastructure.Tools;

namespace YoutubeDownloader.App.ViewModels;

/// <summary>Shell view model: page navigation, sidebar badge, taskbar progress, toasts and batch notifications.</summary>
public sealed class MainViewModel : ObservableObject, IDisposable
{
    private readonly NewDownloadViewModel _newDownload;
    private readonly QueueViewModel _queue;
    private readonly HistoryViewModel _history;
    private readonly SettingsViewModel _settings;
    private readonly MusicViewModel _music;
    private readonly DownloadManager _manager;
    private readonly SettingsService _settingsService;
    private readonly ToolsService _tools;
    private readonly TrayService _tray;
    private readonly string? _startupNotice;
    private object _currentPage;
    private string _section = "new";
    private string _toastText = "";
    private bool _toastVisible;
    private int _toastVersion;
    private int _activeCount;
    private double _taskbarProgressValue;
    private TaskbarItemProgressState _taskbarProgressState = TaskbarItemProgressState.None;
    private bool _disposed;

    public MainViewModel(
        NewDownloadViewModel newDownload,
        QueueViewModel queue,
        HistoryViewModel history,
        SettingsViewModel settings,
        MusicViewModel music,
        DownloadManager manager,
        SettingsService settingsService,
        ToolsService tools,
        TrayService tray,
        string? startupNotice = null)
    {
        _newDownload = newDownload;
        _queue = queue;
        _history = history;
        _settings = settings;
        _music = music;
        _manager = manager;
        _settingsService = settingsService;
        _tools = tools;
        _tray = tray;
        _startupNotice = startupNotice;
        _currentPage = _newDownload;

        NavigateCommand = new RelayCommand(parameter =>
        {
            if (parameter is string section)
            {
                Navigate(section);
            }
        });

        _newDownload.BatchEnqueued += OnBatchEnqueued;
        _history.RetryEnqueued += OnHistoryRetry;
        _manager.BatchFinished += OnBatchFinished;
        _manager.StateChanged += OnManagerStateChanged;
        UpdateShellState();
    }

    public ICommand NavigateCommand { get; }
    public object CurrentPage
    {
        get => _currentPage;
        private set => SetProperty(ref _currentPage, value);
    }

    // Two-way bindable on purpose: navigation must also work when a screen reader or UI Automation
    // selects a sidebar radio button directly, without raising a real Click.
    public bool IsNewSelected
    {
        get => _section == "new";
        set
        {
            if (value)
            {
                Navigate("new");
            }
        }
    }

    public bool IsQueueSelected
    {
        get => _section == "queue";
        set
        {
            if (value)
            {
                Navigate("queue");
            }
        }
    }

    public bool IsHistorySelected
    {
        get => _section == "history";
        set
        {
            if (value)
            {
                Navigate("history");
            }
        }
    }

    public bool IsSettingsSelected
    {
        get => _section == "settings";
        set
        {
            if (value)
            {
                Navigate("settings");
            }
        }
    }

    public bool IsMusicSelected
    {
        get => _section == "music";
        set
        {
            if (value)
            {
                Navigate("music");
            }
        }
    }

    public int ActiveCount
    {
        get => _activeCount;
        private set
        {
            if (SetProperty(ref _activeCount, value))
            {
                OnPropertyChanged(nameof(HasActiveCount));
                OnPropertyChanged(nameof(ActiveCountText));
            }
        }
    }

    public bool HasActiveCount => _activeCount > 0;
    public string ActiveCountText => _activeCount > 0 ? _activeCount.ToString() : "";
    public string VersionText => "Автор: Виталий Осипов · ver1.1";

    public double TaskbarProgressValue
    {
        get => _taskbarProgressValue;
        private set => SetProperty(ref _taskbarProgressValue, value);
    }

    public TaskbarItemProgressState TaskbarProgressState
    {
        get => _taskbarProgressState;
        private set => SetProperty(ref _taskbarProgressState, value);
    }

    public string ToastText
    {
        get => _toastText;
        private set => SetProperty(ref _toastText, value);
    }

    public bool ToastVisible
    {
        get => _toastVisible;
        private set => SetProperty(ref _toastVisible, value);
    }

    public SettingsService SettingsService => _settingsService;
    public DownloadManager Manager => _manager;

    /// <summary>First-run check: if tools are missing, go to Settings; otherwise greet the user with a toast.</summary>
    public async Task InitializeAsync()
    {
        try
        {
            var status = await _tools.CheckAsync(_tools.Resolve(_settingsService.Settings));
            if (!status.AllAvailable)
            {
                Navigate("settings");
                ShowToast("Для начала установите yt-dlp и ffmpeg в разделе «Инструменты».");
            }
            else if (!_settingsService.Settings.HasCompletedOnboarding)
            {
                _settingsService.Update(s => s.HasCompletedOnboarding = true);
                ShowToast(_startupNotice ?? "Всё готово. Вставьте ссылку — и можно скачивать.");
            }
            else if (!string.IsNullOrWhiteSpace(_startupNotice))
            {
                ShowToast(_startupNotice!);
            }
        }
        catch (Exception ex)
        {
            AppLog.Error("Startup tool check failed.", ex);
        }
    }

    public void ShowToast(string text)
    {
        ToastText = text;
        ToastVisible = true;
        var version = ++_toastVersion;
        _ = HideToastAfterDelayAsync(version);
    }

    private async Task HideToastAfterDelayAsync(int version)
    {
        try
        {
            await Task.Delay(4200);
        }
        catch
        {
            return;
        }

        if (version == _toastVersion && !_disposed)
        {
            ToastVisible = false;
        }
    }

    public void Navigate(string section)
    {
        object page;
        switch (section)
        {
            case "queue":
                page = _queue;
                break;
            case "history":
                page = _history;
                break;
            case "settings":
                page = _settings;
                break;
            case "music":
                page = _music;
                break;
            default:
                section = "new";
                page = _newDownload;
                break;
        }

        _section = section;
        CurrentPage = page;
        OnPropertyChanged(nameof(IsNewSelected));
        OnPropertyChanged(nameof(IsQueueSelected));
        OnPropertyChanged(nameof(IsHistorySelected));
        OnPropertyChanged(nameof(IsSettingsSelected));
        OnPropertyChanged(nameof(IsMusicSelected));
        if (section == "settings")
        {
            _settings.OnActivated();
        }
    }

    private void OnBatchEnqueued(object? sender, EventArgs e)
    {
        Navigate("queue");
        ShowToast("Загрузки добавлены в очередь.");
    }

    private void OnHistoryRetry(object? sender, EventArgs e)
    {
        Navigate("queue");
        ShowToast("Загрузка снова в очереди.");
    }

    private void OnBatchFinished(object? sender, BatchFinishedEventArgs e)
    {
        var batch = e.Batch;
        var message = batch.CompletedCount == batch.Total
            ? $"Готово: {batch.CompletedCount} из {batch.Total}."
            : $"Готово {batch.CompletedCount} из {batch.Total}" +
              (batch.FailedCount > 0 ? $", с ошибкой {batch.FailedCount}" : "") +
              (batch.CanceledCount > 0 ? $", отменено {batch.CanceledCount}" : "") + ".";
        ShowToast($"Пакет завершён. {message}");
        if (_settingsService.Settings.NotificationsEnabled && !batch.IsAllCompleted)
        {
            _tray.ShowBalloon("YouTube Downloader", $"Пакет завершён. {message}");
        }
        else if (_settingsService.Settings.NotificationsEnabled)
        {
            _tray.ShowBalloon("YouTube Downloader", $"Пакет завершён. {message}");
        }
    }

    private void OnManagerStateChanged(object? sender, EventArgs e) => UpdateShellState();

    private void UpdateShellState()
    {
        ActiveCount = _manager.ActiveCount;
        if (_manager.HasActiveWork)
        {
            TaskbarProgressValue = Math.Clamp(_manager.OverallProgressPercent / 100.0, 0, 1);
            TaskbarProgressState = TaskbarItemProgressState.Normal;
        }
        else
        {
            TaskbarProgressState = TaskbarItemProgressState.None;
            TaskbarProgressValue = 0;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _newDownload.BatchEnqueued -= OnBatchEnqueued;
        _history.RetryEnqueued -= OnHistoryRetry;
        _manager.BatchFinished -= OnBatchFinished;
        _manager.StateChanged -= OnManagerStateChanged;
    }
}
