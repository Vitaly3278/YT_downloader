using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using YoutubeDownloader.App.ViewModels;

namespace YoutubeDownloader.App.Views;

public partial class NewDownloadPage : UserControl
{
    public NewDownloadPage()
    {
        InitializeComponent();
    }

    /// <summary>
    /// The page scrolls as a whole so nothing is ever cut off on small screens. The preview list keeps its own
    /// wheel scrolling; everywhere else the wheel scrolls the page (including over combo boxes, whose value
    /// should not change accidentally while scrolling).
    /// </summary>
    protected override void OnPreviewMouseWheel(MouseWheelEventArgs e)
    {
        if (e.Handled)
        {
            return;
        }

        if (IsDescendantOf(e.OriginalSource as DependencyObject, PreviewList))
        {
            // Let the list scroll itself while it still has room in the requested direction.
            // At its boundary (or when all items fit) the wheel continues to the page instead of being swallowed.
            var listScroll = FindScrollViewer(PreviewList);
            var canScrollList = listScroll is not null &&
                                (e.Delta < 0
                                    ? listScroll.VerticalOffset < listScroll.ScrollableHeight - 0.5
                                    : e.Delta > 0 && listScroll.VerticalOffset > 0.5);
            if (canScrollList)
            {
                base.OnPreviewMouseWheel(e);
                return;
            }
        }

        PageScroll.ScrollToVerticalOffset(PageScroll.VerticalOffset - e.Delta / 3.0);
        e.Handled = true;
    }

    private static ScrollViewer? FindScrollViewer(DependencyObject root)
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is ScrollViewer viewer)
            {
                return viewer;
            }

            var nested = FindScrollViewer(child);
            if (nested is not null)
            {
                return nested;
            }
        }

        return null;
    }

    private static bool IsDescendantOf(DependencyObject? source, DependencyObject ancestor)
    {
        while (source is not null)
        {
            if (ReferenceEquals(source, ancestor))
            {
                return true;
            }

            source = source is Visual or Visual3D
                ? VisualTreeHelper.GetParent(source)
                : LogicalTreeHelper.GetParent(source);
        }

        return false;
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.UnicodeText) || e.Data.GetDataPresent(DataFormats.Text)
            ? DragDropEffects.Copy
            : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (DataContext is not NewDownloadViewModel vm)
        {
            return;
        }

        var text = e.Data.GetData(DataFormats.UnicodeText) as string ?? e.Data.GetData(DataFormats.Text) as string;
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        vm.InputText = text.Trim();
        if (vm.CanAdd)
        {
            vm.AddCommand.Execute(null);
        }
    }

    private void OnMenuButtonClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { ContextMenu: not null } button)
        {
            return;
        }

        button.ContextMenu.PlacementTarget = button;
        button.ContextMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        button.ContextMenu.HorizontalOffset = -176;
        button.ContextMenu.VerticalOffset = 4;
        button.ContextMenu.IsOpen = true;
    }
}
