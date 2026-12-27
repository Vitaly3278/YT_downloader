using System.Windows.Input;
using System.Windows.Controls;

namespace YoutubeDownloader.App.Views;

public partial class SettingsPage : UserControl
{
    public SettingsPage()
    {
        InitializeComponent();
    }

    /// <summary>
    /// Settings are taller than the window on many screens. The wheel must scroll the page even when the pointer
    /// is over a dropdown or toggle; otherwise the user cannot reach the Tools section.
    /// </summary>
    protected override void OnPreviewMouseWheel(MouseWheelEventArgs e)
    {
        if (e.Handled)
        {
            return;
        }

        SettingsScroll.ScrollToVerticalOffset(SettingsScroll.VerticalOffset - e.Delta / 3.0);
        e.Handled = true;
    }
}
