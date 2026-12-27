namespace YoutubeDownloader.App.Dialogs;

public enum DialogChoice
{
    Primary,
    Secondary,
    Cancel,
}

/// <summary>All window-level interactions the view models need. Keeps view models testable and free of UI code.</summary>
public interface IDialogService
{
    DialogChoice ShowChoice(string title, string message, string primaryText, string? secondaryText = null, string? cancelText = "Отмена");
    string? PickFolder(string? initialDirectory, string title);
    string? PickFile(string title, string filter, string? initialFile = null);
}

