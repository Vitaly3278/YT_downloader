using System;
using System.IO;
using System.Linq;
using System.Windows;
using Microsoft.Win32;
using YoutubeDownloader.App.Views;

namespace YoutubeDownloader.App.Dialogs;

public sealed class DialogService : IDialogService
{
    public DialogChoice ShowChoice(string title, string message, string primaryText, string? secondaryText = null, string? cancelText = "Отмена")
    {
        var dialog = new ChoiceDialog(title, message, primaryText, secondaryText, cancelText);
        var owner = CurrentOwner();
        if (owner is not null)
        {
            dialog.Owner = owner;
        }

        dialog.ShowDialog();
        return dialog.Result;
    }

    public string? PickFolder(string? initialDirectory, string title)
    {
        var dialog = new OpenFolderDialog
        {
            Title = title,
            Multiselect = false,
        };
        if (!string.IsNullOrWhiteSpace(initialDirectory) && Directory.Exists(initialDirectory))
        {
            dialog.InitialDirectory = initialDirectory;
        }

        var owner = CurrentOwner();
        var result = owner is not null ? dialog.ShowDialog(owner) : dialog.ShowDialog();
        return result == true ? dialog.FolderName : null;
    }

    public string? PickFile(string title, string filter, string? initialFile = null)
    {
        var dialog = new OpenFileDialog
        {
            Title = title,
            Filter = filter,
            CheckFileExists = true,
            Multiselect = false,
        };
        if (!string.IsNullOrWhiteSpace(initialFile))
        {
            var directory = Path.GetDirectoryName(initialFile);
            if (!string.IsNullOrWhiteSpace(directory) && Directory.Exists(directory))
            {
                dialog.InitialDirectory = directory;
                dialog.FileName = Path.GetFileName(initialFile);
            }
        }

        var owner = CurrentOwner();
        var result = owner is not null ? dialog.ShowDialog(owner) : dialog.ShowDialog();
        return result == true ? dialog.FileName : null;
    }

    private static Window? CurrentOwner()
    {
        var app = Application.Current;
        if (app is null)
        {
            return null;
        }

        var active = app.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive && w.IsVisible);
        if (active is not null)
        {
            return active;
        }

        return app.MainWindow is { IsVisible: true } main ? main : null;
    }
}

