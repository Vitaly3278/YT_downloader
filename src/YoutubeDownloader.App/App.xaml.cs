using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using YoutubeDownloader.App.Dialogs;
using YoutubeDownloader.App.Services;
using YoutubeDownloader.App.ViewModels;
using YoutubeDownloader.Core.Models;
using YoutubeDownloader.Infrastructure;
using YoutubeDownloader.Infrastructure.Filesystem;
using YoutubeDownloader.Infrastructure.Logging;
using YoutubeDownloader.Infrastructure.Processes;
using YoutubeDownloader.Infrastructure.Storage;
using YoutubeDownloader.Infrastructure.Tools;

namespace YoutubeDownloader.App;

/// <summary>Manual composition root: no DI container is needed for an app of this size.</summary>
public sealed class AppServices : IDisposable
{
    public required AppPaths Paths { get; init; }
    public required SettingsService Settings { get; init; }
    public required HistoryStore History { get; init; }
    public required QueueStateStore QueueState { get; init; }
    public required ToolsService Tools { get; init; }
    public required DownloadManager Manager { get; init; }
    public required ThemeService Theme { get; init; }
    public required TrayService Tray { get; init; }
    public required IDialogService Dialogs { get; init; }
    public required MainViewModel Main { get; init; }
    public required NewDownloadViewModel NewDownload { get; init; }
    public required QueueViewModel Queue { get; init; }
    public required HistoryViewModel HistoryPage { get; init; }
    public required SettingsViewModel SettingsPage { get; init; }
    public required MusicViewModel Music { get; init; }

    public static AppServices Create()
    {
        var paths = AppPaths.CreateDefault();
        paths.EnsureDataDirectory();
        AppLog.Configure(paths.LogsDirectory);
        AppLog.Info("Application starting.");

        var settings = new SettingsService(paths);
        var previousDefaultFolder = settings.Settings.DefaultOutputFolder;
        // v1.1 moved the default from Videos\YouTube Downloader to Downloads\YouTube Downloader.
        // Only the old default is migrated; a folder the user chose manually is never changed.
        var legacyVideosFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "YouTube Downloader");
        var newDefaultFolder = AppSettings.GetDefaultFolder();
        if (SamePath(previousDefaultFolder, legacyVideosFolder) && !SamePath(previousDefaultFolder, newDefaultFolder))
        {
            settings.Update(s => s.DefaultOutputFolder = newDefaultFolder);
        }

        string? folderNotice = null;
        var currentDefaultFolder = settings.Settings.DefaultOutputFolder;
        if (!FolderAccess.IsWritable(currentDefaultFolder))
        {
            foreach (var candidate in FolderAccess.GetFallbackCandidates(currentDefaultFolder, paths.DataDirectory))
            {
                if (!FolderAccess.IsWritable(candidate))
                {
                    continue;
                }

                settings.Update(s => s.DefaultOutputFolder = candidate);
                folderNotice = $"Папка по умолчанию «{currentDefaultFolder}» недоступна для записи. Загрузки будут сохраняться в «{candidate}».";
                AppLog.Warn($"Default output folder \"{currentDefaultFolder}\" is not writable; using \"{candidate}\".");
                break;
            }
        }

        var history = new HistoryStore(paths) { Limit = Math.Max(20, settings.Settings.HistoryLimit) };
        var queueState = new QueueStateStore(paths);
        var runner = new ProcessRunner();
        var client = new YtDlpClient(runner);
        var metadata = new YtDlpMetadataService(client);
        var tools = new ToolsService(paths, runner);
        var dialogs = new DialogService();
        var theme = new ThemeService();
        var tray = new TrayService();
        var manager = new DownloadManager(client, tools, settings, history, queueState);
        if (!SamePath(previousDefaultFolder, settings.Settings.DefaultOutputFolder))
        {
            manager.RelocateOutputForFolderChange(previousDefaultFolder, settings.Settings.DefaultOutputFolder);
        }

        var newDownload = new NewDownloadViewModel(metadata, tools, settings, manager, history, dialogs);
        var queue = new QueueViewModel(manager, dialogs);
        var historyPage = new HistoryViewModel(history, manager, dialogs);
        var settingsPage = new SettingsViewModel(settings, tools, dialogs, paths);
        var music = new MusicViewModel(new MusicLibraryStore(paths), settings, dialogs);
        var main = new MainViewModel(newDownload, queue, historyPage, settingsPage, music, manager, settings, tools, tray, folderNotice);
        theme.Apply(settings.Settings.Theme);

        return new AppServices
        {
            Paths = paths,
            Settings = settings,
            History = history,
            QueueState = queueState,
            Tools = tools,
            Manager = manager,
            Theme = theme,
            Tray = tray,
            Dialogs = dialogs,
            Main = main,
            NewDownload = newDownload,
            Queue = queue,
            HistoryPage = historyPage,
            SettingsPage = settingsPage,
            Music = music,
        };
    }

    public void Dispose()
    {
        try
        {
            Main.Dispose();
            Music.Dispose();
            Manager.Dispose();
            Tray.Dispose();
            AppLog.Info("Application stopped.");
        }
        catch (Exception ex)
        {
            AppLog.Error("Error during shutdown.", ex);
        }
    }

    private static bool SamePath(string? left, string? right)
    {
        if (string.IsNullOrWhiteSpace(left) || string.IsNullOrWhiteSpace(right))
        {
            return false;
        }

        try
        {
            return string.Equals(
                Path.GetFullPath(left).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                Path.GetFullPath(right).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
        }
    }
}

public partial class App : Application
{
    public AppServices? Services { get; private set; }

    public App()
    {
        // A last-resort safety net: a single failed UI update must not kill an in-progress download batch.
        DispatcherUnhandledException += (_, args) =>
        {
            AppLog.Error("Unhandled exception on the UI thread.", args.Exception);
            args.Handled = true;
            try
            {
                Services?.Main.ShowToast("Произошла ошибка интерфейса: " + args.Exception.Message);
            }
            catch
            {
                // the toast itself must never throw during error handling
            }
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            AppLog.Error("Unhandled exception on a background thread.", args.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            AppLog.Error("Unobserved task exception.", args.Exception);
            args.SetObserved();
        };
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        try
        {
            Services = AppServices.Create();
            var window = new MainWindow { DataContext = Services.Main };
            MainWindow = window;
            window.InitializeServices(Services);
            window.Show();
            _ = Services.Main.InitializeAsync();
        }
        catch (Exception ex)
        {
            AppLog.Error("Fatal error during startup.", ex);
            MessageBox.Show(
                "Не удалось запустить приложение.\n\n" + ex.Message + "\n\nПодробности записаны в журнал: " + (AppLog.CurrentFile ?? "недоступен"),
                "YouTube Downloader",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Services?.Dispose();
        Services = null;
        base.OnExit(e);
    }
}
