using System;
using System.ComponentModel;
using System.Threading.Tasks;
using System.Windows;
using YoutubeDownloader.App.Dialogs;
using YoutubeDownloader.App.Services;
using YoutubeDownloader.App.ViewModels;
using YoutubeDownloader.Infrastructure.Logging;

namespace YoutubeDownloader.App;

public partial class MainWindow : Window
{
    private AppServices? _services;
    private bool _allowClose;
    private bool _closeDialogOpen;

    public MainWindow()
    {
        InitializeComponent();
        SourceInitialized += (_, _) => _services?.Theme.ApplyToWindow(this);
        Loaded += (_, _) => _services?.Theme.ApplyToWindow(this);
    }

    public void InitializeServices(AppServices services)
    {
        _services = services;
        services.Settings.Changed += OnSettingsChanged;
        services.Tray.ShowRequested += OnTrayShowRequested;
        services.Tray.ExitRequested += OnTrayExitRequested;
        StateChanged += OnWindowStateChanged;
    }

    private void OnSettingsChanged(object? sender, EventArgs e)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(ApplyTheme));
            return;
        }

        ApplyTheme();
    }

    private void ApplyTheme()
    {
        if (_services is null)
        {
            return;
        }

        try
        {
            if (_services.Theme.Setting != _services.Settings.Settings.Theme)
            {
                _services.Theme.Apply(_services.Settings.Settings.Theme);
            }

            _services.Theme.ApplyToWindow(this);
        }
        catch (Exception ex)
        {
            AppLog.Error("Theme update failed.", ex);
        }
    }

    private void OnWindowStateChanged(object? sender, EventArgs e)
    {
        if (_services is not null && WindowState == WindowState.Minimized && _services.Settings.Settings.MinimizeToTray)
        {
            HideToTray();
        }
    }

    private void OnTrayShowRequested(object? sender, EventArgs e) => Dispatcher.Invoke(ShowFromTray);

    private void OnTrayExitRequested(object? sender, EventArgs e) => Dispatcher.Invoke(() =>
    {
        ShowFromTray();
        Close();
    });

    public void ShowFromTray()
    {
        if (!IsVisible)
        {
            Show();
        }

        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Activate();
    }

    private void HideToTray()
    {
        Hide();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (_allowClose)
        {
            base.OnClosing(e);
            return;
        }

        if (_closeDialogOpen)
        {
            e.Cancel = true;
            return;
        }

        if (_services is not null && _services.Manager.HasActiveWork)
        {
            e.Cancel = true;
            _closeDialogOpen = true;
            _ = HandleActiveCloseAsync();
            return;
        }

        if (_services is not null && _services.Settings.Settings.MinimizeToTray)
        {
            e.Cancel = true;
            HideToTray();
            return;
        }

        base.OnClosing(e);
    }

    private async Task HandleActiveCloseAsync()
    {
        if (_services is null)
        {
            return;
        }

        var choice = _services.Dialogs.ShowChoice(
            "Загрузки ещё идут",
            $"Активных загрузок: {_services.Manager.ActiveCount}. Если выйти сейчас, незавершённые загрузки остановятся и при следующем запуске их можно будет продолжить.",
            "Свернуть в трей",
            "Прервать и выйти",
            "Остаться в приложении");
        _closeDialogOpen = false;

        if (choice == DialogChoice.Primary)
        {
            HideToTray();
        }
        else if (choice == DialogChoice.Secondary)
        {
            await ExitAsync();
        }
    }

    private async Task ExitAsync()
    {
        if (_services is null)
        {
            _allowClose = true;
            Close();
            return;
        }

        try
        {
            await _services.Manager.ShutdownAsync();
        }
        catch (Exception ex)
        {
            AppLog.Error("Error while stopping downloads for exit.", ex);
        }

        _allowClose = true;
        Close();
    }

    protected override void OnClosed(EventArgs e)
    {
        if (_services is not null)
        {
            _services.Settings.Changed -= OnSettingsChanged;
            _services.Tray.ShowRequested -= OnTrayShowRequested;
            _services.Tray.ExitRequested -= OnTrayExitRequested;
            StateChanged -= OnWindowStateChanged;
        }

        base.OnClosed(e);
        Application.Current?.Shutdown();
    }
}
