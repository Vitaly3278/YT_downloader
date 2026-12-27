using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using YoutubeDownloader.App.Dialogs;
using YoutubeDownloader.App.Mvvm;
using YoutubeDownloader.App.Services;
using YoutubeDownloader.Core.Formatting;
using YoutubeDownloader.Core.Models;
using YoutubeDownloader.Infrastructure;
using YoutubeDownloader.Infrastructure.Logging;
using YoutubeDownloader.Infrastructure.Storage;
using YoutubeDownloader.Infrastructure.Tools;

namespace YoutubeDownloader.App.ViewModels;

/// <summary>Settings page. Every change is written to disk immediately; tools can be checked and installed here.</summary>
public sealed class SettingsViewModel : ObservableObject
{
    private readonly SettingsService _settings;
    private readonly ToolsService _tools;
    private readonly IDialogService _dialogs;
    private readonly AppPaths _paths;
    private bool _loading;
    private bool _toolsBusy;
    private string _toolsMessage = "";
    private bool _toolsMessageIsError;
    private string _toolsProgress = "";
    private bool _ytDlpOk;
    private bool _ffmpegOk;
    private string _ytDlpLocation = "";
    private string _ffmpegLocation = "";
    private string _ytDlpStatus = "Не проверялся";
    private string _ffmpegStatus = "Не проверялся";
    private OptionItem<string> _selectedTheme;
    private OptionItem<DownloadFormat> _selectedDefaultFormat;
    private OptionItem<VideoQuality> _selectedDefaultMp4;
    private OptionItem<int> _selectedDefaultMp3;
    private OptionItem<CodecPreference> _selectedCodec;
    private OptionItem<int> _selectedConcurrency;
    private OptionItem<int> _selectedAutoPauseEvery;
    private OptionItem<int> _selectedAutoPauseSeconds;

    public SettingsViewModel(SettingsService settings, ToolsService tools, IDialogService dialogs, AppPaths paths)
    {
        _settings = settings;
        _tools = tools;
        _dialogs = dialogs;
        _paths = paths;

        ThemeOptions = new[]
        {
            new OptionItem<string>("System", "Как в системе"),
            new OptionItem<string>("Light", "Светлая"),
            new OptionItem<string>("Dark", "Тёмная"),
        };
        DefaultFormatOptions = new[]
        {
            new OptionItem<DownloadFormat>(DownloadFormat.Mp4, "MP4 · видео"),
            new OptionItem<DownloadFormat>(DownloadFormat.Mp3, "MP3 · только звук"),
        };
        DefaultMp4Options = new[]
        {
            new OptionItem<VideoQuality>(VideoQuality.Best, "Лучшее доступное"),
            new OptionItem<VideoQuality>(VideoQuality.P2160, "до 2160p · 4K"),
            new OptionItem<VideoQuality>(VideoQuality.P1440, "до 1440p · 2K"),
            new OptionItem<VideoQuality>(VideoQuality.P1080, "до 1080p · Full HD"),
            new OptionItem<VideoQuality>(VideoQuality.P720, "до 720p · HD"),
            new OptionItem<VideoQuality>(VideoQuality.P480, "до 480p"),
            new OptionItem<VideoQuality>(VideoQuality.P360, "до 360p"),
        };
        DefaultMp3Options = new[]
        {
            new OptionItem<int>(320, "320 кбит/с"),
            new OptionItem<int>(256, "256 кбит/с"),
            new OptionItem<int>(192, "192 кбит/с"),
            new OptionItem<int>(128, "128 кбит/с"),
        };
        CodecOptions = new[]
        {
            new OptionItem<CodecPreference>(CodecPreference.Compatible, "Совместимый · H.264 + AAC"),
            new OptionItem<CodecPreference>(CodecPreference.MaxQuality, "Максимальное качество · любой кодек"),
        };
        ConcurrencyOptions = new[]
        {
            new OptionItem<int>(1, "1 · строго по очереди"),
            new OptionItem<int>(2, "2 · рекомендуется"),
            new OptionItem<int>(3, "3"),
            new OptionItem<int>(4, "4 · максимум"),
        };
        AutoPauseEveryOptions = new[]
        {
            new OptionItem<int>(2, "2 загрузки"),
            new OptionItem<int>(3, "3 загрузки"),
            new OptionItem<int>(4, "4 загрузки"),
            new OptionItem<int>(5, "5 загрузок"),
            new OptionItem<int>(10, "10 загрузок"),
        };
        AutoPauseSecondsOptions = new[]
        {
            new OptionItem<int>(10, "10 секунд"),
            new OptionItem<int>(15, "15 секунд"),
            new OptionItem<int>(30, "30 секунд"),
            new OptionItem<int>(60, "1 минута"),
            new OptionItem<int>(120, "2 минуты"),
            new OptionItem<int>(180, "3 минуты"),
            new OptionItem<int>(300, "5 минут"),
        };
        _selectedTheme = ThemeOptions[0];
        _selectedDefaultFormat = DefaultFormatOptions[0];
        _selectedDefaultMp4 = DefaultMp4Options[0];
        _selectedDefaultMp3 = DefaultMp3Options[0];
        _selectedCodec = CodecOptions[0];
        _selectedConcurrency = ConcurrencyOptions[1];
        _selectedAutoPauseEvery = AutoPauseEveryOptions[0];
        _selectedAutoPauseSeconds = AutoPauseSecondsOptions.First(o => o.Value == 180);
        SyncFromSettings();

        RefreshToolsCommand = new AsyncRelayCommand(() => RefreshToolsAsync(), () => !_toolsBusy, OnToolsCommandError);
        InstallYtDlpCommand = new AsyncRelayCommand(InstallYtDlpAsync, () => !_toolsBusy, OnToolsCommandError);
        InstallFfmpegCommand = new AsyncRelayCommand(InstallFfmpegAsync, () => !_toolsBusy, OnToolsCommandError);
        BrowseYtDlpCommand = new RelayCommand(BrowseYtDlp, () => !_toolsBusy);
        BrowseFfmpegCommand = new RelayCommand(BrowseFfmpeg, () => !_toolsBusy);
        UseAutoToolsCommand = new RelayCommand(UseAutoTools, () => !_toolsBusy);
        BrowseDefaultFolderCommand = new RelayCommand(BrowseDefaultFolder);
        BrowseCookiesCommand = new RelayCommand(BrowseCookies);
        ClearCookiesCommand = new RelayCommand(ClearCookies, () => !string.IsNullOrWhiteSpace(CookiesFilePath));
        OpenLogsCommand = new RelayCommand(() => ShellOpen.OpenFolder(_paths.LogsDirectory));
        ResetSettingsCommand = new RelayCommand(ResetSettings);
    }

    private AppSettings S => _settings.Settings;

    public IReadOnlyList<OptionItem<string>> ThemeOptions { get; }
    public IReadOnlyList<OptionItem<DownloadFormat>> DefaultFormatOptions { get; }
    public IReadOnlyList<OptionItem<VideoQuality>> DefaultMp4Options { get; }
    public IReadOnlyList<OptionItem<int>> DefaultMp3Options { get; }
    public IReadOnlyList<OptionItem<CodecPreference>> CodecOptions { get; }
    public IReadOnlyList<OptionItem<int>> ConcurrencyOptions { get; }
    public IReadOnlyList<OptionItem<int>> AutoPauseEveryOptions { get; }
    public IReadOnlyList<OptionItem<int>> AutoPauseSecondsOptions { get; }

    public AsyncRelayCommand RefreshToolsCommand { get; }
    public AsyncRelayCommand InstallYtDlpCommand { get; }
    public AsyncRelayCommand InstallFfmpegCommand { get; }
    public RelayCommand BrowseYtDlpCommand { get; }
    public RelayCommand BrowseFfmpegCommand { get; }
    public RelayCommand UseAutoToolsCommand { get; }
    public RelayCommand BrowseDefaultFolderCommand { get; }
    public RelayCommand BrowseCookiesCommand { get; }
    public RelayCommand ClearCookiesCommand { get; }
    public RelayCommand OpenLogsCommand { get; }
    public RelayCommand ResetSettingsCommand { get; }

    public string DefaultFolder => S.DefaultOutputFolder;
    public string CookiesFilePath => S.CookiesFilePath;
    public bool HasCookies => !string.IsNullOrWhiteSpace(S.CookiesFilePath);
    public string CookiesDisplay => HasCookies ? S.CookiesFilePath : "Не выбран";

    public OptionItem<string> SelectedTheme
    {
        get => _selectedTheme;
        set
        {
            if (value is not null && SetProperty(ref _selectedTheme, value) && !_loading)
            {
                _settings.Update(s => s.Theme = value.Value);
            }
        }
    }

    public OptionItem<DownloadFormat> SelectedDefaultFormat
    {
        get => _selectedDefaultFormat;
        set
        {
            if (value is not null && SetProperty(ref _selectedDefaultFormat, value) && !_loading)
            {
                _settings.Update(s => s.DefaultFormat = value.Value);
            }
        }
    }

    public OptionItem<VideoQuality> SelectedDefaultMp4
    {
        get => _selectedDefaultMp4;
        set
        {
            if (value is not null && SetProperty(ref _selectedDefaultMp4, value) && !_loading)
            {
                _settings.Update(s => s.DefaultMp4Quality = value.Value);
            }
        }
    }

    public OptionItem<int> SelectedDefaultMp3
    {
        get => _selectedDefaultMp3;
        set
        {
            if (value is not null && SetProperty(ref _selectedDefaultMp3, value) && !_loading)
            {
                _settings.Update(s => s.DefaultMp3Bitrate = value.Value);
            }
        }
    }

    public OptionItem<CodecPreference> SelectedCodec
    {
        get => _selectedCodec;
        set
        {
            if (value is not null && SetProperty(ref _selectedCodec, value) && !_loading)
            {
                _settings.Update(s => s.CodecPreference = value.Value);
            }
        }
    }

    public OptionItem<int> SelectedConcurrency
    {
        get => _selectedConcurrency;
        set
        {
            if (value is not null && SetProperty(ref _selectedConcurrency, value) && !_loading)
            {
                _settings.Update(s => s.ConcurrentDownloads = value.Value);
            }
        }
    }

    public string FilenameTemplate
    {
        get => S.FilenameTemplate;
        set
        {
            var normalized = string.IsNullOrWhiteSpace(value) ? AppSettings.DefaultTemplate : value.Trim();
            if (normalized == S.FilenameTemplate && normalized == (value ?? "").Trim())
            {
                OnPropertyChanged();
                OnPropertyChanged(nameof(FilenamePreview));
                return;
            }

            _settings.Update(s => s.FilenameTemplate = normalized);
            OnPropertyChanged();
            OnPropertyChanged(nameof(FilenamePreview));
        }
    }

    public string FilenamePreview
    {
        get
        {
            var name = FileNamingService.BuildBaseName(
                FilenameTemplate,
                new FileNamingContext("Пример названия видео", "Канал", "dQw4w9WgXcQ", "1080p", 1, new DateTime(2026, 12, 27)));
            return name + ".mp4";
        }
    }

    public string TemplateHelp => "Доступные теги: {title}, {channel}, {id}, {index}, {quality}, {date}. Расширение добавляется автоматически. Для MP3 шаблон не используется: имя сохраняется как «Исполнитель - Название», только буквы/цифры/пробелы, до 30 символов.";

    public bool EmbedThumbnail
    {
        get => S.EmbedThumbnail;
        set
        {
            if (S.EmbedThumbnail == value)
            {
                return;
            }

            _settings.Update(s => s.EmbedThumbnail = value);
            OnPropertyChanged();
            OnPropertyChanged(nameof(EmbedSummary));
        }
    }

    public bool EmbedMetadata
    {
        get => S.EmbedMetadata;
        set
        {
            if (S.EmbedMetadata == value)
            {
                return;
            }

            _settings.Update(s => s.EmbedMetadata = value);
            OnPropertyChanged();
            OnPropertyChanged(nameof(EmbedSummary));
        }
    }

    public bool PlaylistSubfolder
    {
        get => S.PlaylistSubfolder;
        set
        {
            if (S.PlaylistSubfolder == value)
            {
                return;
            }

            _settings.Update(s => s.PlaylistSubfolder = value);
            OnPropertyChanged();
        }
    }

    public bool NotificationsEnabled
    {
        get => S.NotificationsEnabled;
        set
        {
            if (S.NotificationsEnabled == value)
            {
                return;
            }

            _settings.Update(s => s.NotificationsEnabled = value);
            OnPropertyChanged();
        }
    }

    public bool MinimizeToTray
    {
        get => S.MinimizeToTray;
        set
        {
            if (S.MinimizeToTray == value)
            {
                return;
            }

            _settings.Update(s => s.MinimizeToTray = value);
            OnPropertyChanged();
        }
    }

    public bool AutoPauseEnabled
    {
        get => S.AutoPauseEnabled;
        set
        {
            if (S.AutoPauseEnabled == value)
            {
                return;
            }

            _settings.Update(s => s.AutoPauseEnabled = value);
            OnPropertyChanged();
        }
    }

    public OptionItem<int> SelectedAutoPauseEvery
    {
        get => _selectedAutoPauseEvery;
        set
        {
            if (value is not null && SetProperty(ref _selectedAutoPauseEvery, value) && !_loading)
            {
                _settings.Update(s => s.AutoPauseEvery = value.Value);
            }
        }
    }

    public OptionItem<int> SelectedAutoPauseSeconds
    {
        get => _selectedAutoPauseSeconds;
        set
        {
            if (value is not null && SetProperty(ref _selectedAutoPauseSeconds, value) && !_loading)
            {
                _settings.Update(s => s.AutoPauseSeconds = value.Value);
            }
        }
    }

    public string EmbedSummary =>
        $"Обложка: {(S.EmbedThumbnail ? "вкл" : "выкл")} · метаданные: {(S.EmbedMetadata ? "вкл" : "выкл")}";

    public bool ToolsBusy
    {
        get => _toolsBusy;
        private set
        {
            if (SetProperty(ref _toolsBusy, value))
            {
                RefreshToolsCommand.RaiseCanExecuteChanged();
                InstallYtDlpCommand.RaiseCanExecuteChanged();
                InstallFfmpegCommand.RaiseCanExecuteChanged();
                BrowseYtDlpCommand.RaiseCanExecuteChanged();
                BrowseFfmpegCommand.RaiseCanExecuteChanged();
                UseAutoToolsCommand.RaiseCanExecuteChanged();
                OnPropertyChanged(nameof(CanInstallTools));
            }
        }
    }

    public bool CanInstallTools => !_toolsBusy;
    public string ToolsMessage { get => _toolsMessage; private set => SetProperty(ref _toolsMessage, value); }
    public bool ToolsMessageIsError { get => _toolsMessageIsError; private set => SetProperty(ref _toolsMessageIsError, value); }
    public string ToolsProgress { get => _toolsProgress; private set => SetProperty(ref _toolsProgress, value); }
    public bool HasToolsProgress => !string.IsNullOrWhiteSpace(_toolsProgress);
    public bool YtDlpOk { get => _ytDlpOk; private set => SetProperty(ref _ytDlpOk, value); }
    public bool FfmpegOk { get => _ffmpegOk; private set => SetProperty(ref _ffmpegOk, value); }
    public string YtDlpLocation { get => _ytDlpLocation; private set => SetProperty(ref _ytDlpLocation, value); }
    public string FfmpegLocation { get => _ffmpegLocation; private set => SetProperty(ref _ffmpegLocation, value); }
    public string YtDlpStatus { get => _ytDlpStatus; private set => SetProperty(ref _ytDlpStatus, value); }
    public string FfmpegStatus { get => _ffmpegStatus; private set => SetProperty(ref _ffmpegStatus, value); }
    public bool YtDlpMissing => !_ytDlpOk;
    public bool FfmpegMissing => !_ffmpegOk;
    public string VersionText => "YouTube Downloader · ver1.1 · .NET 8 · WPF";
    public string AuthorText => "Автор: Виталий Осипов";

    /// <summary>Called by MainViewModel whenever the settings page becomes visible.</summary>
    public void OnActivated()
    {
        _ = RefreshToolsAsync(showBusyMessage: false);
    }

    private async Task RefreshToolsAsync(bool showBusyMessage = true)
    {
        ToolsBusy = true;
        if (showBusyMessage && string.IsNullOrWhiteSpace(ToolsMessage))
        {
            ToolsMessage = "Проверяю инструменты…";
        }

        ToolsProgress = "";
        OnPropertyChanged(nameof(HasToolsProgress));
        try
        {
            var resolved = _tools.Resolve(S);
            var status = await _tools.CheckAsync(resolved);
            YtDlpOk = status.YtDlpAvailable;
            FfmpegOk = status.FfmpegAvailable;
            YtDlpLocation = status.YtDlpPath ?? "не найден";
            FfmpegLocation = status.FfmpegPath ?? "не найден";
            var ytDlpFileExists = !string.IsNullOrEmpty(status.YtDlpPath) && File.Exists(status.YtDlpPath);
            var ffmpegFileExists = !string.IsNullOrEmpty(status.FfmpegPath) && File.Exists(status.FfmpegPath);
            YtDlpStatus = status.YtDlpAvailable
                ? $"Готово · {status.YtDlpVersion ?? "установлен"}"
                : ytDlpFileExists ? "Файл найден, но не запускается" : "Не найден";
            FfmpegStatus = status.FfmpegAvailable
                ? $"Готово · {status.FfmpegVersion ?? "установлен"}"
                : ffmpegFileExists ? "Файл найден, но не запускается" : "Не найден";
            ToolsMessageIsError = !status.AllAvailable;
            ToolsMessage = status.AllAvailable
                ? "Инструменты готовы к работе. yt-dlp можно обновить в любой момент — YouTube часто меняет защиту."
                : ytDlpFileExists != status.YtDlpAvailable || ffmpegFileExists != status.FfmpegAvailable
                    ? "Файл инструмента найден, но не запускается. Возможно, загрузка повреждена или файл блокирует антивирус. Нажмите «Установить / обновить» ещё раз или укажите другой файл."
                    : "Не хватает инструментов. Нажмите «Установить» рядом с отсутствующим компонентом.";
            OnPropertyChanged(nameof(YtDlpMissing));
            OnPropertyChanged(nameof(FfmpegMissing));
        }
        catch (Exception ex)
        {
            AppLog.Error("Tools check failed.", ex);
            ToolsMessage = "Не удалось проверить инструменты: " + ex.Message;
            ToolsMessageIsError = true;
        }
        finally
        {
            ToolsBusy = false;
        }
    }

    private async Task InstallYtDlpAsync()
    {
        ToolsBusy = true;
        ToolsMessageIsError = false;
        ToolsMessage = "Скачиваю yt-dlp с GitHub…";
        var progress = new Progress<string>(message =>
        {
            ToolsProgress = message;
            OnPropertyChanged(nameof(HasToolsProgress));
        });
        try
        {
            await _tools.InstallYtDlpAsync(progress);
            _settings.Update(s => s.YtDlpPath = "");
            ToolsBusy = false;
            await RefreshToolsAsync();
            if (YtDlpOk)
            {
                ToolsMessageIsError = false;
                ToolsMessage = "yt-dlp установлен. " + (FfmpegOk ? "Можно скачивать." : "Осталось установить ffmpeg.");
            }
            else
            {
                ToolsMessageIsError = true;
                ToolsMessage = "yt-dlp скачан, но не запускается. Попробуйте установить заново или указать другой файл; возможно, его блокирует антивирус.";
            }
        }
        catch (Exception ex)
        {
            AppLog.Error("yt-dlp installation failed.", ex);
            ToolsMessage = "Не удалось установить yt-dlp: " + ex.Message;
            ToolsMessageIsError = true;
        }
        finally
        {
            ToolsBusy = false;
            ToolsProgress = "";
            OnPropertyChanged(nameof(HasToolsProgress));
        }
    }

    private async Task InstallFfmpegAsync()
    {
        ToolsBusy = true;
        ToolsMessageIsError = false;
        ToolsMessage = "Скачиваю ffmpeg с GitHub (около 100 МБ)…";
        var progress = new Progress<string>(message =>
        {
            ToolsProgress = message;
            OnPropertyChanged(nameof(HasToolsProgress));
        });
        try
        {
            await _tools.InstallFfmpegAsync(progress);
            _settings.Update(s => s.FfmpegPath = "");
            ToolsBusy = false;
            await RefreshToolsAsync();
            if (FfmpegOk)
            {
                ToolsMessageIsError = false;
                ToolsMessage = "ffmpeg установлен. " + (YtDlpOk ? "Можно скачивать." : "Осталось установить yt-dlp.");
            }
            else
            {
                ToolsMessageIsError = true;
                ToolsMessage = "ffmpeg скачан, но не запускается. Попробуйте установить заново или указать другой файл; возможно, его блокирует антивирус.";
            }
        }
        catch (Exception ex)
        {
            AppLog.Error("ffmpeg installation failed.", ex);
            ToolsMessage = "Не удалось установить ffmpeg: " + ex.Message;
            ToolsMessageIsError = true;
        }
        finally
        {
            ToolsBusy = false;
            ToolsProgress = "";
            OnPropertyChanged(nameof(HasToolsProgress));
        }
    }

    private void BrowseYtDlp()
    {
        var picked = _dialogs.PickFile("Выберите yt-dlp.exe", "yt-dlp.exe|yt-dlp.exe|Исполняемые файлы (*.exe)|*.exe", S.YtDlpPath);
        if (picked is not null)
        {
            _settings.Update(s => s.YtDlpPath = picked);
            _ = RefreshToolsAsync();
        }
    }

    private void BrowseFfmpeg()
    {
        var picked = _dialogs.PickFile("Выберите ffmpeg.exe", "ffmpeg.exe|ffmpeg.exe|Исполняемые файлы (*.exe)|*.exe", S.FfmpegPath);
        if (picked is not null)
        {
            _settings.Update(s => s.FfmpegPath = picked);
            _ = RefreshToolsAsync();
        }
    }

    private void UseAutoTools()
    {
        _settings.Update(s =>
        {
            s.YtDlpPath = "";
            s.FfmpegPath = "";
        });
        _ = RefreshToolsAsync();
    }

    private void BrowseDefaultFolder()
    {
        var picked = _dialogs.PickFolder(S.DefaultOutputFolder, "Папка для сохранения по умолчанию");
        if (picked is not null)
        {
            _settings.Update(s => s.DefaultOutputFolder = picked);
            OnPropertyChanged(nameof(DefaultFolder));
        }
    }

    private void BrowseCookies()
    {
        var picked = _dialogs.PickFile("Выберите файл cookies (формат Netscape)", "Файлы cookies (*.txt)|*.txt|Все файлы (*.*)|*.*", S.CookiesFilePath);
        if (picked is not null)
        {
            _settings.Update(s => s.CookiesFilePath = picked);
            OnPropertyChanged(nameof(CookiesFilePath));
            OnPropertyChanged(nameof(CookiesDisplay));
            OnPropertyChanged(nameof(HasCookies));
            ClearCookiesCommand.RaiseCanExecuteChanged();
        }
    }

    private void ClearCookies()
    {
        _settings.Update(s => s.CookiesFilePath = "");
        OnPropertyChanged(nameof(CookiesFilePath));
        OnPropertyChanged(nameof(CookiesDisplay));
        OnPropertyChanged(nameof(HasCookies));
        ClearCookiesCommand.RaiseCanExecuteChanged();
    }

    private void ResetSettings()
    {
        var choice = _dialogs.ShowChoice(
            "Сбросить настройки?",
            "Папка сохранения, формат, оформление и остальные параметры вернутся к значениям по умолчанию. История загрузок и файлы не затрагиваются.",
            "Сбросить настройки",
            secondaryText: null,
            cancelText: "Отмена");
        if (choice != DialogChoice.Primary)
        {
            return;
        }

        _loading = true;
        _settings.Replace(new AppSettings());
        SyncFromSettings();
        _loading = false;
        NotifyAll();
        _ = RefreshToolsAsync();
    }

    private void SyncFromSettings()
    {
        var s = S;
        _selectedTheme = ThemeOptions.FirstOrDefault(o => o.Value == s.Theme) ?? ThemeOptions[0];
        _selectedDefaultFormat = DefaultFormatOptions.First(o => o.Value == s.DefaultFormat);
        _selectedDefaultMp4 = DefaultMp4Options.FirstOrDefault(o => o.Value == s.DefaultMp4Quality) ?? DefaultMp4Options[0];
        _selectedDefaultMp3 = DefaultMp3Options.FirstOrDefault(o => o.Value == s.DefaultMp3Bitrate) ?? DefaultMp3Options[0];
        _selectedCodec = CodecOptions.FirstOrDefault(o => o.Value == s.CodecPreference) ?? CodecOptions[0];
        _selectedConcurrency = ConcurrencyOptions.FirstOrDefault(o => o.Value == s.ConcurrentDownloads) ?? ConcurrencyOptions[1];
        _selectedAutoPauseEvery = AutoPauseEveryOptions.FirstOrDefault(o => o.Value == s.AutoPauseEvery) ?? AutoPauseEveryOptions[0];
        _selectedAutoPauseSeconds = AutoPauseSecondsOptions.FirstOrDefault(o => o.Value == s.AutoPauseSeconds)
                                    ?? AutoPauseSecondsOptions.First(o => o.Value == 180);
    }

    private void OnToolsCommandError(Exception ex)
    {
        AppLog.Error("Tools command failed.", ex);
        ToolsMessage = "Не удалось выполнить операцию: " + ex.Message;
        ToolsMessageIsError = true;
        ToolsBusy = false;
    }
}
