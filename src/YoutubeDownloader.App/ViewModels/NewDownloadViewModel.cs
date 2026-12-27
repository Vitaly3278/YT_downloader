using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
using YoutubeDownloader.App.Dialogs;
using YoutubeDownloader.App.Mvvm;
using YoutubeDownloader.App.Services;
using YoutubeDownloader.Core.Errors;
using YoutubeDownloader.Core.Formatting;
using YoutubeDownloader.Core.Media;
using YoutubeDownloader.Core.Models;
using YoutubeDownloader.Core.Parsing;
using YoutubeDownloader.Infrastructure.Logging;
using YoutubeDownloader.Infrastructure.Processes;
using YoutubeDownloader.Infrastructure.Storage;
using YoutubeDownloader.Infrastructure.Tools;

namespace YoutubeDownloader.App.ViewModels;

/// <summary>The "New download" page: paste links, preview, select, choose options and enqueue.</summary>
public sealed class NewDownloadViewModel : ObservableObject
{
    private const int MetadataConcurrency = 3;

    private readonly YtDlpMetadataService _metadata;
    private readonly ToolsService _tools;
    private readonly SettingsService _settings;
    private readonly DownloadManager _manager;
    private readonly HistoryStore _history;
    private readonly IDialogService _dialogs;
    private readonly ObservableCollection<PreviewItemViewModel> _items = new();
    private readonly IReadOnlyList<OptionItem<VideoQuality>> _mp4QualityOptions;
    private readonly IReadOnlyList<OptionItem<int>> _mp3BitrateOptions;
    private readonly IReadOnlyList<OptionItem<CodecPreference>> _codecOptions;

    private CancellationTokenSource? _parseCts;
    private string _inputText = "";
    private bool _isParsing;
    private string _parsingText = "";
    private string _noticeText = "";
    private string _noticeKind = "Empty";
    private string _searchText = "";
    private string _outputFolder;
    private DownloadFormat _selectedFormat;
    private OptionItem<VideoQuality> _selectedMp4Option;
    private OptionItem<int> _selectedMp3Option;
    private OptionItem<CodecPreference> _selectedCodecOption;
    private int _selectedMp3Bitrate;
    private bool _embedThumbnail;
    private bool _embedMetadata;
    private bool _playlistSubfolder;

    public NewDownloadViewModel(
        YtDlpMetadataService metadata,
        ToolsService tools,
        SettingsService settings,
        DownloadManager manager,
        HistoryStore history,
        IDialogService dialogs)
    {
        _metadata = metadata;
        _tools = tools;
        _settings = settings;
        _manager = manager;
        _history = history;
        _dialogs = dialogs;
        var current = settings.Settings;

        _mp4QualityOptions = new[]
        {
            new OptionItem<VideoQuality>(VideoQuality.Best, "Лучшее доступное качество"),
            new OptionItem<VideoQuality>(VideoQuality.P2160, "2160p · 4K"),
            new OptionItem<VideoQuality>(VideoQuality.P1440, "1440p · 2K"),
            new OptionItem<VideoQuality>(VideoQuality.P1080, "1080p · Full HD"),
            new OptionItem<VideoQuality>(VideoQuality.P720, "720p · HD"),
            new OptionItem<VideoQuality>(VideoQuality.P480, "480p"),
            new OptionItem<VideoQuality>(VideoQuality.P360, "360p"),
        };
        _mp3BitrateOptions = new[]
        {
            new OptionItem<int>(320, "320 кбит/с · максимум"),
            new OptionItem<int>(256, "256 кбит/с · высокое"),
            new OptionItem<int>(192, "192 кбит/с · стандарт"),
            new OptionItem<int>(128, "128 кбит/с · компактно"),
        };
        _codecOptions = new[]
        {
            new OptionItem<CodecPreference>(CodecPreference.Compatible, "Совместимый · H.264 + AAC"),
            new OptionItem<CodecPreference>(CodecPreference.MaxQuality, "Максимальное качество · любой кодек"),
        };

        _selectedFormat = current.DefaultFormat;
        _selectedMp4Option = _mp4QualityOptions.FirstOrDefault(o => o.Value == current.DefaultMp4Quality) ?? _mp4QualityOptions[0];
        _selectedMp3Bitrate = AppSettings.NearestBitrate(current.DefaultMp3Bitrate);
        _selectedMp3Option = _mp3BitrateOptions.First(o => o.Value == _selectedMp3Bitrate);
        _selectedCodecOption = _codecOptions.FirstOrDefault(o => o.Value == current.CodecPreference) ?? _codecOptions[0];
        _outputFolder = current.DefaultOutputFolder;
        _embedThumbnail = current.EmbedThumbnail;
        _embedMetadata = current.EmbedMetadata;
        _playlistSubfolder = current.PlaylistSubfolder;

        ItemsView = CollectionViewSource.GetDefaultView(_items);
        ItemsView.Filter = FilterItem;

        AddCommand = new AsyncRelayCommand(AddInputAsync, () => CanAdd, OnCommandError);
        PasteCommand = new AsyncRelayCommand(PasteAsync, () => !IsParsing, OnCommandError);
        CancelParsingCommand = new RelayCommand(() => _parseCts?.Cancel(), () => IsParsing);
        ClearInputCommand = new RelayCommand(ClearInput, () => !IsParsing && !string.IsNullOrWhiteSpace(InputText));
        BrowseFolderCommand = new RelayCommand(BrowseFolder, () => !IsParsing);
        OpenFolderCommand = new RelayCommand(() => ShellOpen.OpenFolder(OutputFolder), () => Directory.Exists(OutputFolder));
        SelectAllCommand = new RelayCommand(SelectAll, () => HasAvailable);
        SelectNoneCommand = new RelayCommand(SelectNone, () => SelectedCount > 0);
        InvertSelectionCommand = new RelayCommand(InvertSelection, () => HasAvailable);
        DownloadCommand = new RelayCommand(DownloadSelected, () => CanDownload);
    }

    public ObservableCollection<PreviewItemViewModel> Items => _items;
    public ICollectionView ItemsView { get; }
    public IReadOnlyList<OptionItem<VideoQuality>> Mp4QualityOptions => _mp4QualityOptions;
    public IReadOnlyList<OptionItem<int>> Mp3BitrateOptions => _mp3BitrateOptions;
    public IReadOnlyList<OptionItem<CodecPreference>> CodecOptions => _codecOptions;

    public AsyncRelayCommand AddCommand { get; }
    public AsyncRelayCommand PasteCommand { get; }
    public RelayCommand CancelParsingCommand { get; }
    public RelayCommand ClearInputCommand { get; }
    public RelayCommand BrowseFolderCommand { get; }
    public RelayCommand OpenFolderCommand { get; }
    public RelayCommand SelectAllCommand { get; }
    public RelayCommand SelectNoneCommand { get; }
    public RelayCommand InvertSelectionCommand { get; }
    public RelayCommand DownloadCommand { get; }

    /// <summary>Raised after selected items were added to the queue (the main window navigates to "Downloads").</summary>
    public event EventHandler? BatchEnqueued;

    public string InputText
    {
        get => _inputText;
        set
        {
            if (SetProperty(ref _inputText, value ?? ""))
            {
                OnPropertyChanged(nameof(CanAdd));
                OnPropertyChanged(nameof(InputHintVisible));
                AddCommand.RaiseCanExecuteChanged();
                ClearInputCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public bool InputHintVisible => string.IsNullOrEmpty(_inputText);

    public bool IsParsing
    {
        get => _isParsing;
        private set
        {
            if (SetProperty(ref _isParsing, value))
            {
                OnPropertyChanged(nameof(CanAdd));
                OnPropertyChanged(nameof(CanDownload));
                OnPropertyChanged(nameof(IsNotParsing));
                AddCommand.RaiseCanExecuteChanged();
                PasteCommand.RaiseCanExecuteChanged();
                CancelParsingCommand.RaiseCanExecuteChanged();
                ClearInputCommand.RaiseCanExecuteChanged();
                DownloadCommand.RaiseCanExecuteChanged();
                SelectAllCommand.RaiseCanExecuteChanged();
                SelectNoneCommand.RaiseCanExecuteChanged();
                InvertSelectionCommand.RaiseCanExecuteChanged();
                BrowseFolderCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public bool IsNotParsing => !_isParsing;

    public string ParsingText
    {
        get => _parsingText;
        private set => SetProperty(ref _parsingText, value);
    }

    public string NoticeText
    {
        get => _noticeText;
        private set
        {
            if (SetProperty(ref _noticeText, value))
            {
                OnPropertyChanged(nameof(HasNotice));
            }
        }
    }

    public string NoticeKind
    {
        get => _noticeKind;
        private set => SetProperty(ref _noticeKind, value);
    }

    public bool HasNotice => !string.IsNullOrWhiteSpace(_noticeText);

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value ?? ""))
            {
                ItemsView.Refresh();
                OnPropertyChanged(nameof(IsFilteredEmpty));
                OnPropertyChanged(nameof(HasVisibleItems));
            }
        }
    }

    public string OutputFolder
    {
        get => _outputFolder;
        private set
        {
            if (SetProperty(ref _outputFolder, value))
            {
                OpenFolderCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public DownloadFormat SelectedFormat
    {
        get => _selectedFormat;
        private set
        {
            if (SetProperty(ref _selectedFormat, value))
            {
                OnPropertyChanged(nameof(IsMp3Selected));
                OnPropertyChanged(nameof(IsMp4Selected));
                ApplyOptionsToItems();
            }
        }
    }

    public bool IsMp3Selected
    {
        get => _selectedFormat == DownloadFormat.Mp3;
        set
        {
            if (value)
            {
                SelectedFormat = DownloadFormat.Mp3;
            }
        }
    }

    public bool IsMp4Selected
    {
        get => _selectedFormat == DownloadFormat.Mp4;
        set
        {
            if (value)
            {
                SelectedFormat = DownloadFormat.Mp4;
            }
        }
    }

    public OptionItem<int> SelectedMp3Option
    {
        get => _selectedMp3Option;
        set
        {
            if (value is not null && SetProperty(ref _selectedMp3Option, value))
            {
                _selectedMp3Bitrate = value.Value;
                ApplyOptionsToItems();
            }
        }
    }

    public OptionItem<VideoQuality> SelectedMp4Option
    {
        get => _selectedMp4Option;
        set
        {
            if (value is not null && SetProperty(ref _selectedMp4Option, value))
            {
                ApplyOptionsToItems();
            }
        }
    }

    public OptionItem<CodecPreference> SelectedCodecOption
    {
        get => _selectedCodecOption;
        set
        {
            if (value is not null)
            {
                SetProperty(ref _selectedCodecOption, value);
            }
        }
    }

    public bool EmbedThumbnail
    {
        get => _embedThumbnail;
        set => SetProperty(ref _embedThumbnail, value);
    }

    public bool EmbedMetadata
    {
        get => _embedMetadata;
        set => SetProperty(ref _embedMetadata, value);
    }

    public bool PlaylistSubfolder
    {
        get => _playlistSubfolder;
        set => SetProperty(ref _playlistSubfolder, value);
    }

    public int TotalCount => _items.Count;
    public int AvailableCount => _items.Count(x => x.IsAvailable);
    public int UnavailableCount => _items.Count(x => !x.IsAvailable);
    public int SelectedCount => _items.Count(x => x.IsSelected && x.IsAvailable);
    public bool HasItems => _items.Count > 0;
    public bool IsEmpty => _items.Count == 0;
    public bool HasAvailable => AvailableCount > 0;
    public bool HasSelection => SelectedCount > 0;
    public bool CanAdd => !_isParsing && !string.IsNullOrWhiteSpace(_inputText);
    public bool CanDownload => !_isParsing && SelectedCount > 0;
    public bool HasVisibleItems => ItemsView.Cast<object>().Any();
    public bool IsFilteredEmpty => HasItems && !HasVisibleItems;

    public string SelectionCaption
    {
        get
        {
            var text = $"Выбрано {SelectedCount} из {AvailableCount}";
            if (UnavailableCount > 0)
            {
                text += $" · недоступно {UnavailableCount}";
            }

            return text;
        }
    }

    public string SummaryText
    {
        get
        {
            var selected = _items.Where(x => x.IsSelected && x.IsAvailable).ToList();
            if (selected.Count == 0)
            {
                return HasItems ? "Отметьте ролики, которые нужно скачать" : "";
            }

            long estimatedBytes = 0;
            double duration = 0;
            foreach (var item in selected)
            {
                estimatedBytes += DisplayFormatting.EstimateSizeBytes(
                    item.EffectiveFormat,
                    item.EffectiveQuality,
                    item.EffectiveBitrate,
                    item.Metadata.DurationSeconds);
                duration += item.Metadata.DurationSeconds;
            }

            var parts = new List<string> { $"Выбрано {selected.Count} из {AvailableCount}" };
            if (estimatedBytes > 0)
            {
                parts.Add("≈ " + DisplayFormatting.FormatBytes(estimatedBytes));
            }

            var durationText = DisplayFormatting.FormatDurationEstimate(duration);
            if (!string.IsNullOrWhiteSpace(durationText))
            {
                parts.Add(durationText);
            }

            return string.Join(" · ", parts);
        }
    }

    public string SearchCountText => string.IsNullOrWhiteSpace(_searchText) ? "" : $"Найдено: {ItemsView.Cast<object>().Count()}";

    public string EmptyStateTitle => "Пока ничего не добавлено";
    public string EmptyStateSubtitle => "Вставьте одну или несколько ссылок на видео, Shorts, плейлист или канал. Можно перетащить ссылки в поле выше.";

    private async Task AddInputAsync()
    {
        if (IsParsing)
        {
            return;
        }

        var links = LinkParser.ParseMany(InputText);
        if (links.Count == 0)
        {
            SetNotice("Вставьте ссылку на видео, плейлист или канал.", "Error");
            return;
        }

        var settings = _settings.Settings;
        var tools = _tools.Resolve(settings);
        if (string.IsNullOrEmpty(tools.YtDlpPath))
        {
            SetNotice("Не найден yt-dlp. Установите его в разделе «Настройки → Инструменты» — без него не получится получить данные о видео.", "Error");
            return;
        }

        ClearNotice();
        var issues = new List<string>();
        var operations = new List<LinkInfo>();
        foreach (var link in links)
        {
            if (link.Kind == LinkKind.Invalid)
            {
                issues.Add($"«{Shorten(link.OriginalText)}»: {link.Error}");
                continue;
            }

            if (link.Kind == LinkKind.Video && link.HasPlaylistContext)
            {
                var choice = _dialogs.ShowChoice(
                    "Это видео из плейлиста",
                    "Ссылка ведёт на видео, которое входит в плейлист. Что добавить в список загрузки?",
                    "Только это видео",
                    "Весь плейлист",
                    "Не добавлять");
                if (choice == DialogChoice.Primary)
                {
                    operations.Add(link with { HasPlaylistContext = false, PlaylistId = null });
                }
                else if (choice == DialogChoice.Secondary)
                {
                    operations.Add(new LinkInfo(LinkKind.Playlist, link.OriginalText, link.PlaylistUrl!, PlaylistId: link.PlaylistId));
                }

                continue;
            }

            operations.Add(link);
        }

        if (operations.Count == 0)
        {
            ApplyFinalNotice(issues, 0, 0);
            return;
        }

        var cookies = string.IsNullOrWhiteSpace(settings.CookiesFilePath) ? null : settings.CookiesFilePath;
        using var cts = new CancellationTokenSource();
        _parseCts = cts;
        IsParsing = true;
        ParsingText = "Получаю данные о видео, плейлистах и каналах…";
        var added = 0;
        var duplicates = 0;
        try
        {
            using var gate = new SemaphoreSlim(MetadataConcurrency);
            var tasks = operations
                .Select(async link =>
                {
                    await gate.WaitAsync(cts.Token);
                    try
                    {
                        return await ProcessLinkAsync(link, tools, cookies, cts.Token);
                    }
                    finally
                    {
                        gate.Release();
                    }
                })
                .ToList();

            var results = await Task.WhenAll(tasks);
            foreach (var result in results)
            {
                issues.AddRange(result.Issues);
                foreach (var video in result.Videos)
                {
                    if (string.IsNullOrWhiteSpace(video.VideoId) || _items.Any(x => x.VideoId == video.VideoId))
                    {
                        duplicates++;
                        continue;
                    }

                    var item = CreateItem(video);
                    _items.Add(item);
                    added++;
                }
            }
        }
        catch (OperationCanceledException)
        {
            issues.Add("Разбор ссылок отменён.");
        }
        catch (Exception ex)
        {
            AppLog.Error("Unexpected error while adding input links.", ex);
            issues.Add("Непредвиденная ошибка при разборе ссылок: " + ex.Message);
        }
        finally
        {
            _parseCts = null;
            cts.Dispose();
            IsParsing = false;
            ParsingText = "";
        }

        if (added > 0)
        {
            InputText = "";
        }

        RefreshListState();
        ApplyFinalNotice(issues, added, duplicates);
    }

    private async Task PasteAsync()
    {
        string text;
        try
        {
            text = Clipboard.ContainsText() ? Clipboard.GetText() : "";
        }
        catch (Exception ex)
        {
            AppLog.Warn("Clipboard read failed: " + ex.Message);
            SetNotice("Не удалось прочитать буфер обмена. Вставьте ссылку в поле вручную (Ctrl+V).", "Error");
            return;
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            SetNotice("Буфер обмена пуст или не содержит текста.", "Info");
            return;
        }

        InputText = text.Trim();
        ClearNotice();
        if (CanAdd)
        {
            await AddInputAsync();
        }
    }

    private async Task<OpResult> ProcessLinkAsync(LinkInfo link, ToolPaths tools, string? cookies, CancellationToken cancellationToken)
    {
        var result = new OpResult();
        var isChannel = link.Kind == LinkKind.Channel;
        if ((link.Kind == LinkKind.Playlist && link.PlaylistId is not null) || isChannel)
        {
            // A plain channel link expands the "Videos" tab (all full-length uploads). Explicit /shorts or /streams
            // tab links are respected by ChannelLinks, so those can be fetched separately.
            var listingUrl = isChannel ? ChannelLinks.GetVideosUrl(link.NormalizedUrl) : link.NormalizedUrl;
            var listingId = isChannel ? "channel:" + link.NormalizedUrl : link.PlaylistId!;
            var kindName = isChannel ? "Канал" : "Плейлист";
            var metadata = await _metadata.GetPlaylistAsync(listingUrl, listingId, tools, cookies, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (!metadata.Success || metadata.Value is null)
            {
                var error = metadata.Error;
                result.Issues.Add($"{kindName} «{Shorten(link.OriginalText)}»: {error?.Title}. {error?.Message}");
                return result;
            }

            var playlist = metadata.Value;
            if (playlist.Entries.Count == 0)
            {
                result.Issues.Add(isChannel
                    ? $"На вкладке «Видео» канала «{playlist.Title}» нет доступных роликов. Для Shorts или трансляций вставьте ссылку на соответствующую вкладку канала."
                    : $"В плейлисте «{playlist.Title}» нет доступных видео.");
                return result;
            }

            if (playlist.Entries.Count > _settings.Settings.PlaylistWarningThreshold)
            {
                var choice = _dialogs.ShowChoice(
                    isChannel ? "Большой канал" : "Большой плейлист",
                    $"{(isChannel ? "На канале" : "В плейлисте")} «{playlist.Title}» {DisplayFormatting.FormatCount(playlist.Entries.Count, "видео", "видео", "видео")}. Добавить все в список? Загрузки начнутся только после нажатия «Скачать выбранное».",
                    "Добавить все",
                    secondaryText: null,
                    cancelText: "Отмена");
                if (choice != DialogChoice.Primary)
                {
                    result.Issues.Add($"{kindName} «{playlist.Title}» пропущен.");
                    return result;
                }
            }

            result.Videos.AddRange(playlist.Entries);
            return result;
        }

        if (link.Kind == LinkKind.Video && link.VideoId is not null)
        {
            var metadata = await _metadata.GetVideoAsync(link.VideoUrl!, tools, cookies, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (metadata.Success && metadata.Value is not null)
            {
                result.Videos.Add(metadata.Value);
            }
            else
            {
                var error = metadata.Error;
                result.Videos.Add(MakeUnavailable(link.VideoId, link.VideoUrl!, error));
                result.Issues.Add($"«{Shorten(link.OriginalText)}»: {error?.Title}. {error?.Message}");
            }
        }

        return result;
    }

    private static VideoMetadata MakeUnavailable(string videoId, string url, DownloadError? error) =>
        new()
        {
            VideoId = videoId,
            Url = url,
            Title = "Недоступное видео",
            Channel = "YouTube",
            ThumbnailUrl = YtDlpJson.ThumbnailFor(videoId),
            IsAvailable = false,
            UnavailableReason = error is null ? "Видео недоступно." : $"{error.Title}. {error.Message}",
        };

    private PreviewItemViewModel CreateItem(VideoMetadata video)
    {
        var item = new PreviewItemViewModel(
            video,
            _selectedFormat,
            _selectedMp4Option.Value,
            _selectedMp3Bitrate,
            _history.ContainsCompleted(video.VideoId),
            OnItemChanged,
            RemoveItem);
        return item;
    }

    private void OnItemChanged(PreviewItemViewModel item) => UpdateSummary();

    private void RemoveItem(PreviewItemViewModel item)
    {
        if (_items.Remove(item))
        {
            RefreshListState();
        }
    }

    private void SelectAll()
    {
        foreach (var item in _items.Where(x => x.IsAvailable))
        {
            item.IsSelected = true;
        }

        UpdateSummary();
    }

    private void SelectNone()
    {
        foreach (var item in _items)
        {
            item.IsSelected = false;
        }

        UpdateSummary();
    }

    private void InvertSelection()
    {
        foreach (var item in _items.Where(x => x.IsAvailable))
        {
            item.IsSelected = !item.IsSelected;
        }

        UpdateSummary();
    }

    private void DownloadSelected()
    {
        if (IsParsing)
        {
            return;
        }

        var selected = _items.Where(x => x.IsSelected && x.IsAvailable).ToList();
        if (selected.Count == 0)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(OutputFolder))
        {
            SetNotice("Выберите папку для сохранения.", "Error");
            return;
        }

        var settings = _settings.Settings;
        var tools = _tools.Resolve(settings);
        if (string.IsNullOrEmpty(tools.YtDlpPath) || string.IsNullOrEmpty(tools.FfmpegPath))
        {
            SetNotice("Не найдены yt-dlp и/или ffmpeg. Установите инструменты в разделе «Настройки → Инструменты» и повторите попытку.", "Error");
            return;
        }

        try
        {
            var requests = selected.Select(item => new DownloadRequest(
                item.Url,
                item.VideoId,
                item.Title,
                item.Channel,
                item.Metadata.DurationSeconds,
                item.ThumbnailUrl,
                item.EffectiveFormat,
                item.EffectiveQuality,
                _selectedMp3Bitrate,
                item.PlaylistTitle,
                item.PlaylistIndex,
                item.Metadata.Artist)).ToList();
            var options = new BatchOptions(
                OutputFolder,
                settings.FilenameTemplate,
                _selectedCodecOption.Value,
                EmbedThumbnail,
                EmbedMetadata,
                PlaylistSubfolder);
            _manager.EnqueueBatch(requests, options);
            foreach (var item in selected)
            {
                _items.Remove(item);
            }

            ClearNotice();
            InputText = "";
            SearchText = "";
            RefreshListState();
            BatchEnqueued?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            AppLog.Error("Could not enqueue selected items.", ex);
            SetNotice("Не удалось добавить загрузки в очередь: " + ex.Message, "Error");
        }
    }

    private void ApplyOptionsToItems()
    {
        foreach (var item in _items)
        {
            item.ApplyDefaults(_selectedFormat, _selectedMp4Option.Value, _selectedMp3Bitrate);
        }

        UpdateSummary();
    }

    private void UpdateSummary()
    {
        OnPropertyChanged(nameof(SelectedCount));
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(SelectionCaption));
        OnPropertyChanged(nameof(SummaryText));
        OnPropertyChanged(nameof(CanDownload));
        OnPropertyChanged(nameof(CanAdd));
        OnPropertyChanged(nameof(TotalCount));
        OnPropertyChanged(nameof(AvailableCount));
        OnPropertyChanged(nameof(UnavailableCount));
        OnPropertyChanged(nameof(HasItems));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(HasAvailable));
        OnPropertyChanged(nameof(IsFilteredEmpty));
        OnPropertyChanged(nameof(HasVisibleItems));
        OnPropertyChanged(nameof(SearchCountText));
        DownloadCommand.RaiseCanExecuteChanged();
        SelectAllCommand.RaiseCanExecuteChanged();
        SelectNoneCommand.RaiseCanExecuteChanged();
        InvertSelectionCommand.RaiseCanExecuteChanged();
    }

    private void RefreshListState()
    {
        ItemsView.Refresh();
        UpdateSummary();
    }

    private void BrowseFolder()
    {
        var picked = _dialogs.PickFolder(OutputFolder, "Выберите папку для сохранения");
        if (!string.IsNullOrWhiteSpace(picked))
        {
            OutputFolder = picked;
        }
    }

    private void ClearInput()
    {
        InputText = "";
        ClearNotice();
    }

    private bool FilterItem(object obj)
    {
        if (obj is not PreviewItemViewModel item)
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(_searchText))
        {
            return true;
        }

        var query = _searchText.Trim();
        return item.Title.Contains(query, StringComparison.OrdinalIgnoreCase) ||
               item.Channel.Contains(query, StringComparison.OrdinalIgnoreCase) ||
               item.VideoId.Contains(query, StringComparison.OrdinalIgnoreCase);
    }

    private void ApplyFinalNotice(List<string> issues, int added, int duplicates)
    {
        var summaryParts = new List<string>();
        if (added > 0)
        {
            summaryParts.Add($"Добавлено: {added}");
        }

        if (duplicates > 0)
        {
            summaryParts.Add($"дубликатов пропущено: {duplicates}");
        }

        var summary = summaryParts.Count > 0 ? string.Join(" · ", summaryParts) + "." : "";
        if (issues.Count > 0)
        {
            var details = string.Join("\n", issues.Take(4));
            if (issues.Count > 4)
            {
                details += $"\n…и ещё {issues.Count - 4}";
            }

            var text = string.IsNullOrEmpty(summary) ? details : summary + "\n" + details;
            SetNotice(text, added > 0 ? "Warning" : "Error");
        }
        else if (added > 0)
        {
            SetNotice(summary, "Info");
        }
    }

    private void ClearNotice() => SetNotice("", "Empty");

    private void SetNotice(string text, string kind)
    {
        NoticeText = text;
        NoticeKind = kind;
    }

    private void OnCommandError(Exception ex)
    {
        AppLog.Error("New download page command failed.", ex);
        SetNotice("Непредвиденная ошибка: " + ex.Message, "Error");
    }

    private static string Shorten(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return "";
        }

        return text.Length <= 48 ? text : text[..45] + "…";
    }

    private sealed class OpResult
    {
        public List<VideoMetadata> Videos { get; } = new();
        public List<string> Issues { get; } = new();
    }
}
