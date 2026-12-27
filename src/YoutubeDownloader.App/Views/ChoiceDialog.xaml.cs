using System.Windows;
using System.Windows.Input;
using YoutubeDownloader.App.Dialogs;

namespace YoutubeDownloader.App.Views;

public partial class ChoiceDialog : Window
{
    public ChoiceDialog(string title, string message, string primaryText, string? secondaryText, string? cancelText)
    {
        InitializeComponent();
        TitleText.Text = title;
        MessageText.Text = message;
        PrimaryAction.Content = primaryText;
        SecondaryAction.Content = secondaryText ?? "";
        SecondaryAction.Visibility = string.IsNullOrWhiteSpace(secondaryText) ? Visibility.Collapsed : Visibility.Visible;
        CancelButton.Content = cancelText ?? "Отмена";
        CancelButton.Visibility = string.IsNullOrWhiteSpace(cancelText) ? Visibility.Collapsed : Visibility.Visible;
    }

    public DialogChoice Result { get; private set; } = DialogChoice.Cancel;

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Result = DialogChoice.Cancel;
            Close();
            e.Handled = true;
            return;
        }

        base.OnKeyDown(e);
    }

    private void OnPrimaryClick(object sender, RoutedEventArgs e)
    {
        Result = DialogChoice.Primary;
        Close();
    }

    private void OnSecondaryClick(object sender, RoutedEventArgs e)
    {
        Result = DialogChoice.Secondary;
        Close();
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        Result = DialogChoice.Cancel;
        Close();
    }

    private void OnHeaderMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            try
            {
                DragMove();
            }
            catch
            {
                // dragging can fail when the button is released mid-call
            }
        }
    }
}

