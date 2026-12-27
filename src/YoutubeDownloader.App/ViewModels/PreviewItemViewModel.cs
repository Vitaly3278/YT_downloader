using System;
using System.Windows.Input;
using YoutubeDownloader.App.Mvvm;
using YoutubeDownloader.Core.Formatting;
using YoutubeDownloader.Core.Models;

namespace YoutubeDownloader.App.ViewModels;

/// <summary>One row in the preview list before downloading: selectable, with an optional per-item format override.</summary>
public sealed class PreviewItemViewModel : ObservableObject
{
    private readonly Action<PreviewItemViewModel> _changed;
    private readonly Action<PreviewItemViewModel> _remove;
    private DownloadFormat _defaultFormat;
    private VideoQuality _defaultQuality;
    private int _defaultBitrate;
    private bool _isSelected;

    public PreviewItemViewModel(
        VideoMetadata metadata,
        DownloadFormat defaultFormat,
        VideoQuality defaultQuality,
        int defaultBitrate,
        bool wasDownloaded,
        Action<PreviewItemViewModel> changed,
        Action<PreviewItemViewModel> remove)
    {
        Metadata = metadata;
        _defaultFormat = defaultFormat;
        _defaultQuality = defaultQuality;
        _defaultBitrate = defaultBitrate;
        WasDownloaded = wasDownloaded;
        _changed = changed;
        _remove = remove;
        _isSelected = metadata.IsAvailable;

        RemoveCommand = new RelayCommand(() => _remove(this));
        UsePackageFormatCommand = new RelayCommand(() => SetOverride(null, null));
        OverrideMp3Command = new RelayCommand(() => SetOverride(DownloadFormat.Mp3, null));
        OverrideMp4BestCommand = new RelayCommand(() => SetOverride(DownloadFormat.Mp4, VideoQuality.Best));
        OverrideMp4HdCommand = new RelayCommand(() => SetOverride(DownloadFormat.Mp4, VideoQuality.P1080));
    }

    public VideoMetadata Metadata { get; }

    public ICommand RemoveCommand { get; }
    public ICommand UsePackageFormatCommand { get; }
    public ICommand OverrideMp3Command { get; }
    public ICommand OverrideMp4BestCommand { get; }
    public ICommand OverrideMp4HdCommand { get; }

    public string VideoId => Metadata.VideoId;
    public string Url => Metadata.Url;
    public string Title => Metadata.Title;
    public string Channel => Metadata.Channel;
    public string ThumbnailUrl => Metadata.ThumbnailUrl;
    public bool HasThumbnail => !string.IsNullOrWhiteSpace(Metadata.ThumbnailUrl);
    public bool IsAvailable => Metadata.IsAvailable;
    public string? UnavailableReason => Metadata.UnavailableReason;
    public bool IsUnavailable => !Metadata.IsAvailable;
    public string? PlaylistTitle => Metadata.PlaylistTitle;
    public int PlaylistIndex => Metadata.PlaylistIndex;
    public bool WasDownloaded { get; }

    public string ChannelLine
    {
        get
        {
            var line = string.IsNullOrWhiteSpace(Channel) ? "Неизвестный канал" : Channel;
            if (PlaylistIndex > 0)
            {
                line += $" · #{PlaylistIndex}";
            }

            return line;
        }
    }

    public bool IsLive => Metadata.IsLive;

    public string DurationText => Metadata.IsLive
        ? "ЭФИР"
        : Metadata.DurationSeconds > 0 ? DisplayFormatting.FormatDurationClock(Metadata.DurationSeconds) : "";

    public bool ShowDurationBadge => Metadata.IsLive || Metadata.DurationSeconds > 0;

    public DownloadFormat? FormatOverride { get; private set; }
    public VideoQuality? QualityOverride { get; private set; }
    public DownloadFormat EffectiveFormat => FormatOverride ?? _defaultFormat;
    public VideoQuality EffectiveQuality => QualityOverride ?? _defaultQuality;
    public int EffectiveBitrate => _defaultBitrate;
    public bool IsMp3 => EffectiveFormat == DownloadFormat.Mp3;
    public bool IsOverride => FormatOverride is not null || QualityOverride is not null;

    public string BadgeText => IsAvailable
        ? DisplayFormatting.BadgeLabel(EffectiveFormat, EffectiveQuality, _defaultBitrate)
        : "Недоступно";

    public string OverrideLabel => IsOverride && IsAvailable ? "свой формат" : "";

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            var effective = IsAvailable && value;
            if (SetProperty(ref _isSelected, effective))
            {
                _changed(this);
            }
        }
    }

    public void ApplyDefaults(DownloadFormat format, VideoQuality quality, int bitrate)
    {
        _defaultFormat = format;
        _defaultQuality = quality;
        _defaultBitrate = bitrate;
        OnPropertyChanged(nameof(EffectiveFormat));
        OnPropertyChanged(nameof(EffectiveQuality));
        OnPropertyChanged(nameof(EffectiveBitrate));
        OnPropertyChanged(nameof(IsMp3));
        OnPropertyChanged(nameof(BadgeText));
    }

    private void SetOverride(DownloadFormat? format, VideoQuality? quality)
    {
        FormatOverride = format;
        QualityOverride = quality;
        OnPropertyChanged(nameof(FormatOverride));
        OnPropertyChanged(nameof(QualityOverride));
        OnPropertyChanged(nameof(EffectiveFormat));
        OnPropertyChanged(nameof(EffectiveQuality));
        OnPropertyChanged(nameof(IsMp3));
        OnPropertyChanged(nameof(IsOverride));
        OnPropertyChanged(nameof(OverrideLabel));
        OnPropertyChanged(nameof(BadgeText));
        _changed(this);
    }
}

