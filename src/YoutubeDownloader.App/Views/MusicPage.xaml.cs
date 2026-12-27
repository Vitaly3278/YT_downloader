using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using YoutubeDownloader.App.ViewModels;

namespace YoutubeDownloader.App.Views;

public partial class MusicPage : UserControl
{
    private bool _seeking;
    private double _pendingSeekSeconds;

    public MusicPage()
    {
        InitializeComponent();
    }

    private void OnSeekMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (_seeking || e.ChangedButton != MouseButton.Left || DataContext is not MusicViewModel vm || vm.DurationSeconds <= 0)
        {
            return;
        }

        _seeking = true;
        SeekSlider.CaptureMouse();
        vm.BeginSeek();
        UpdateSeekFromPointer(e, vm);
        e.Handled = true;
    }

    private void OnSeekMouseMove(object sender, MouseEventArgs e)
    {
        if (!_seeking || DataContext is not MusicViewModel vm)
        {
            return;
        }

        if (e.LeftButton == MouseButtonState.Pressed)
        {
            UpdateSeekFromPointer(e, vm);
        }
    }

    private void OnSeekMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_seeking)
        {
            return;
        }

        FinishSeek();
        e.Handled = true;
    }

    private void OnSeekLostMouseCapture(object sender, MouseEventArgs e)
    {
        if (_seeking)
        {
            FinishSeek();
        }
    }

    private void UpdateSeekFromPointer(MouseEventArgs e, MusicViewModel vm)
    {
        if (vm.DurationSeconds <= 0 || SeekSlider.ActualWidth <= 0)
        {
            return;
        }

        var ratio = Math.Clamp(e.GetPosition(SeekSlider).X / SeekSlider.ActualWidth, 0, 1);
        var seconds = ratio * vm.DurationSeconds;
        _pendingSeekSeconds = seconds;
        vm.PreviewSeek(seconds);
    }

    private void FinishSeek()
    {
        _seeking = false;
        if (SeekSlider.IsMouseCaptured)
        {
            SeekSlider.ReleaseMouseCapture();
        }

        if (DataContext is MusicViewModel vm)
        {
            vm.EndSeek(_pendingSeekSeconds);
        }
    }

    private void OnTrackDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is not MusicViewModel vm)
        {
            return;
        }

        if (e.OriginalSource is DependencyObject source &&
            ItemsControl.ContainerFromElement(TrackList, source) is ListBoxItem &&
            vm.SelectedTrack is not null)
        {
            vm.PlayTrack(vm.SelectedTrack);
        }
    }
}
