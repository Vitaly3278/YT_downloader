using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using YoutubeDownloader.App.Dialogs;
using YoutubeDownloader.App.Mvvm;
using YoutubeDownloader.App.Services;
using YoutubeDownloader.Infrastructure.Logging;
using YoutubeDownloader.Infrastructure.Storage;

namespace YoutubeDownloader.App.ViewModels;

public sealed class MusicTrackViewModel : ObservableObject
{
    private bool _isCurrent;
    private int _index;

    public MusicTrackViewModel(string filePath, Mp3Tags tags, int index)
    {
        FilePath = filePath;
        Title = string.IsNullOrWhiteSpace(tags.Title) ? Path.GetFileNameWithoutExtension(filePath) : tags.Title!.Trim();
        Artist = tags.Artist?.Trim() ?? "";
        Album = tags.Album?.Trim() ?? "";
        Year = tags.Year?.Trim() ?? "";
        Genre = tags.Genre?.Trim() ?? "";
        TrackNumber = tags.TrackNumber?.Trim() ?? "";
        BitrateKbps = tags.BitrateKbps;
        SampleRateHz = tags.SampleRateHz;
        Channels = tags.Channels;
        DurationSeconds = tags.DurationSeconds;
        _index = index;
    }

    public string FilePath { get; }
    public string Title { get; }
    public string Artist { get; }
    public string Album { get; }
    public string Year { get; }
    public string Genre { get; }
    public string TrackNumber { get; }
    public int BitrateKbps { get; }
    public int SampleRateHz { get; }
    public int Channels { get; }
    public double DurationSeconds { get; }
    public string DurationText
    {
        get
        {
            if (double.IsNaN(DurationSeconds) || double.IsInfinity(DurationSeconds) || DurationSeconds <= 0)
            {
                return "—";
            }

            var total = (int)Math.Round(DurationSeconds);
            return $"{total / 60:00}:{total % 60:00}";
        }
    }
    public int Index => _index;
    public string IndexText => IsCurrent ? "▶" : _index.ToString("00");
    public string BadgeText => BitrateKbps > 0 ? $"MP3 · {BitrateKbps} кбит/с" : "MP3";

    public string TechLine
    {
        get
        {
            var parts = new List<string> { "MP3" };
            if (BitrateKbps > 0)
            {
                parts.Add($"{BitrateKbps} кбит/с");
            }

            if (SampleRateHz > 0)
            {
                parts.Add((SampleRateHz / 1000.0).ToString("0.#", CultureInfo.InvariantCulture).Replace('.', ',') + " кГц");
            }

            if (Channels == 1)
            {
                parts.Add("моно");
            }
            else if (Channels >= 2)
            {
                parts.Add("стерео");
            }

            try
            {
                var bytes = new FileInfo(FilePath).Length;
                if (bytes >= 1024 * 1024)
                {
                    parts.Add((bytes / (1024.0 * 1024.0)).ToString("0.0", CultureInfo.InvariantCulture).Replace('.', ',') + " МБ");
                }
                else if (bytes >= 1024)
                {
                    parts.Add((bytes / 1024.0).ToString("0.0", CultureInfo.InvariantCulture).Replace('.', ',') + " КБ");
                }
                else if (bytes > 0)
                {
                    parts.Add($"{bytes} Б");
                }
            }
            catch
            {
                // file size is optional info
            }

            if (!string.IsNullOrWhiteSpace(TrackNumber))
            {
                parts.Add("трек " + TrackNumber);
            }

            if (!string.IsNullOrWhiteSpace(Year))
            {
                parts.Add(Year);
            }

            if (!string.IsNullOrWhiteSpace(Genre))
            {
                parts.Add(Genre);
            }

            return string.Join(" · ", parts);
        }
    }

    public string ArtistLine
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(Artist) && !string.IsNullOrWhiteSpace(Album))
            {
                return $"{Artist} · {Album}";
            }

            if (!string.IsNullOrWhiteSpace(Artist))
            {
                return Artist;
            }

            if (!string.IsNullOrWhiteSpace(Album))
            {
                return Album;
            }

            var directory = Path.GetDirectoryName(FilePath);
            return string.IsNullOrWhiteSpace(directory) ? "MP3" : Path.GetFileName(directory);
        }
    }

    public bool IsCurrent
    {
        get => _isCurrent;
        set
        {
            if (SetProperty(ref _isCurrent, value))
            {
                OnPropertyChanged(nameof(IndexText));
            }
        }
    }

    public void SetIndex(int index)
    {
        _index = index;
        OnPropertyChanged(nameof(Index));
        OnPropertyChanged(nameof(IndexText));
    }
}

/// <summary>MP3 player with a folder-based persistent playlist. Playback uses WPF MediaPlayer (no extra codecs).</summary>
public sealed class MusicViewModel : ObservableObject, IDisposable
{
    private const int VisualizerBarCount = 48;
    private readonly MusicLibraryStore _store;
    private readonly SettingsService _settings;
    private readonly IDialogService _dialogs;
    private readonly MediaPlayer _player = new();
    private readonly AudioSpectrumAnalyzer _spectrum = new();
    private readonly DispatcherTimer _timer;
    private readonly List<string> _folders = new();
    private MusicTrackViewModel? _current;
    private MusicTrackViewModel? _selectedTrack;
    private bool _isPlaying;
    private bool _isAdding;
    private bool _disposed;
    private bool _isSeeking;
    private double _positionSeconds;
    private double _durationSeconds;
    private double _volume = 0.8;
    private string _noticeText = "";
    private string _noticeKind = "Empty";
    private double[] _visualizerBars = new double[VisualizerBarCount];
    private OptionItem<string> _selectedEqualizerStyle;
    private double _peakHz;

    public MusicViewModel(MusicLibraryStore store, SettingsService settings, IDialogService dialogs)
    {
        _store = store;
        _settings = settings;
        _dialogs = dialogs;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        _timer.Tick += OnTimerTick;
        _player.MediaOpened += OnMediaOpened;
        _player.MediaEnded += OnMediaEnded;
        _player.MediaFailed += OnMediaFailed;

        EqualizerStyles = new[]
        {
            new OptionItem<string>("Neon", "NEON SPECTRUM"),
            new OptionItem<string>("Retro", "RETRO LED"),
            new OptionItem<string>("Mirror", "MIRROR WAVE"),
        };
        _selectedEqualizerStyle = EqualizerStyles.FirstOrDefault(o => o.Value == settings.Settings.EqualizerStyle) ?? EqualizerStyles[0];

        AddFolderCommand = new AsyncRelayCommand(AddFolderAsync, () => !_isAdding, OnCommandError);
        ClearCommand = new RelayCommand(ClearPlaylist, () => Tracks.Count > 0);
        PlayPauseCommand = new RelayCommand(PlayPause);
        NextCommand = new RelayCommand(PlayNext, () => Tracks.Count > 0);
        PreviousCommand = new RelayCommand(PlayPrevious, () => Tracks.Count > 0);

        UpdateVisualizer(false);
        LoadLibrary();
    }

    public ObservableCollection<MusicTrackViewModel> Tracks { get; } = new();
    public AsyncRelayCommand AddFolderCommand { get; }
    public RelayCommand ClearCommand { get; }
    public RelayCommand PlayPauseCommand { get; }
    public RelayCommand NextCommand { get; }
    public RelayCommand PreviousCommand { get; }
    public IReadOnlyList<OptionItem<string>> EqualizerStyles { get; }
    public bool IsNeonStyle => string.Equals(_selectedEqualizerStyle.Value, "Neon", StringComparison.Ordinal);
    public bool IsRetroStyle => string.Equals(_selectedEqualizerStyle.Value, "Retro", StringComparison.Ordinal);
    public bool IsMirrorStyle => string.Equals(_selectedEqualizerStyle.Value, "Mirror", StringComparison.Ordinal);
    public string PeakLabel => _peakHz > 0 ? $"PEAK {_peakHz:0} Hz" : "PEAK — Hz";

    public OptionItem<string> SelectedEqualizerStyle
    {
        get => _selectedEqualizerStyle;
        set
        {
            if (value is not null && SetProperty(ref _selectedEqualizerStyle, value))
            {
                _settings.Update(s => s.EqualizerStyle = value.Value);
                OnPropertyChanged(nameof(IsNeonStyle));
                OnPropertyChanged(nameof(IsRetroStyle));
                OnPropertyChanged(nameof(IsMirrorStyle));
            }
        }
    }

    public MusicTrackViewModel? SelectedTrack
    {
        get => _selectedTrack;
        set => SetProperty(ref _selectedTrack, value);
    }

    public bool IsPlaying
    {
        get => _isPlaying;
        private set
        {
            if (SetProperty(ref _isPlaying, value))
            {
                OnPropertyChanged(nameof(PlayPauseGlyph));
            }
        }
    }

    public string PlayPauseGlyph => _isPlaying ? "❚❚" : "▶";
    public int TrackCount => Tracks.Count;
    public string TracksCountText => $"ТРЕКОВ: {Tracks.Count}";
    public bool IsEmpty => Tracks.Count == 0;
    public bool HasTracks => Tracks.Count > 0;
    public string NowLabel => _current is null ? "NOW PLAYING // STANDBY" : $"NOW PLAYING // TRACK {_current.Index:00}";
    public string NowTitle => _current?.Title ?? "НИЧЕГО НЕ ИГРАЕТ";
    public string NowArtist => _current?.ArtistLine ?? "Добавьте папку с MP3 и выберите трек";
    public string NowTechLine => _current?.TechLine ?? "MP3 · битрейт · частота · каналы · размер файла";

    public double PositionSeconds
    {
        get => _positionSeconds;
        private set
        {
            if (SetProperty(ref _positionSeconds, value))
            {
                OnPropertyChanged(nameof(PositionText));
            }
        }
    }

    public double DurationSeconds
    {
        get => _durationSeconds;
        private set
        {
            if (SetProperty(ref _durationSeconds, value))
            {
                OnPropertyChanged(nameof(DurationText));
            }
        }
    }

    public string PositionText => FormatTime(_positionSeconds);
    public string DurationText => FormatTime(_durationSeconds);

    public double Volume
    {
        get => _volume;
        set
        {
            var clamped = Math.Clamp(value, 0, 1);
            if (SetProperty(ref _volume, clamped))
            {
                _player.Volume = clamped;
            }
        }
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
    public double[] VisualizerBars => _visualizerBars;

    public void PlayTrack(MusicTrackViewModel? track)
    {
        if (track is null || !Tracks.Contains(track))
        {
            return;
        }

        if (ReferenceEquals(track, _current) && _player.Source is not null)
        {
            PlayPause();
            return;
        }

        try
        {
            _player.Stop();
            _player.Close();
            foreach (var item in Tracks)
            {
                item.IsCurrent = ReferenceEquals(item, track);
            }

            _current = track;
            SelectedTrack = track;
            PositionSeconds = 0;
            DurationSeconds = 0;
            SetNotice("", "Empty");
            _player.Volume = _volume;
            _player.Open(new Uri(track.FilePath, UriKind.Absolute));
            _player.Play();
            _spectrum.Start();
            IsPlaying = true;
            _timer.Start();
            UpdateNowPlaying();
        }
        catch (Exception ex)
        {
            AppLog.Error("Could not start playback: " + track.FilePath, ex);
            IsPlaying = false;
            _timer.Stop();
            _spectrum.Stop();
            SetNotice("Не удалось воспроизвести «" + track.Title + "»: " + ex.Message, "Error");
        }
    }

    public void Seek(double seconds)
    {
        if (_current is null || _player.Source is null)
        {
            return;
        }

        var limit = _durationSeconds > 0 ? _durationSeconds : seconds;
        var value = Math.Clamp(seconds, 0, limit);
        try
        {
            _player.Position = TimeSpan.FromSeconds(value);
            PositionSeconds = value;
        }
        catch (Exception ex)
        {
            AppLog.Warn("Seek failed: " + ex.Message);
        }
    }

    /// <summary>Called when the user starts dragging the progress slider; timer updates pause meanwhile.</summary>
    public void BeginSeek() => _isSeeking = true;

    /// <summary>Shows the pointer position on the slider without touching playback until the mouse is released.</summary>
    public void PreviewSeek(double seconds)
    {
        if (_current is null || _durationSeconds <= 0)
        {
            return;
        }

        PositionSeconds = Math.Clamp(seconds, 0, _durationSeconds);
    }

    public void EndSeek(double seconds)
    {
        _isSeeking = false;
        Seek(seconds);
    }

    private void PlayPause()
    {
        if (Tracks.Count == 0)
        {
            SetNotice("Добавьте папку с MP3-файлами, чтобы начать.", "Warning");
            return;
        }

        if (_current is null || _player.Source is null)
        {
            PlayTrack(SelectedTrack ?? Tracks[0]);
            return;
        }

        try
        {
            if (IsPlaying)
            {
                _player.Pause();
                _spectrum.Stop();
                IsPlaying = false;
                _timer.Stop();
                UpdateVisualizer(false);
            }
            else
            {
                if (_durationSeconds > 0 && _positionSeconds >= _durationSeconds - 0.2)
                {
                    _player.Position = TimeSpan.Zero;
                    PositionSeconds = 0;
                }

                _player.Play();
                _spectrum.Start();
                IsPlaying = true;
                _timer.Start();
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("Play/pause failed: " + ex.Message);
            SetNotice("Не удалось переключить воспроизведение: " + ex.Message, "Error");
        }
    }

    private void PlayNext()
    {
        if (Tracks.Count == 0)
        {
            return;
        }

        var index = _current is null ? -1 : Tracks.IndexOf(_current);
        var next = index + 1;
        if (next >= Tracks.Count)
        {
            _timer.Stop();
            IsPlaying = false;
            _player.Stop();
            _spectrum.Stop();
            UpdateVisualizer(false);
            PositionSeconds = _durationSeconds;
            return;
        }

        PlayTrack(Tracks[next]);
    }

    private void PlayPrevious()
    {
        if (Tracks.Count == 0)
        {
            return;
        }

        if (_current is null)
        {
            PlayTrack(SelectedTrack ?? Tracks[0]);
            return;
        }

        if (_positionSeconds > 3)
        {
            Seek(0);
            return;
        }

        var index = Tracks.IndexOf(_current);
        if (index <= 0)
        {
            Seek(0);
            return;
        }

        PlayTrack(Tracks[index - 1]);
    }

    private async Task AddFolderAsync()
    {
        if (_isAdding)
        {
            return;
        }

        var folder = _dialogs.PickFolder(null, "Выберите папку с MP3-файлами");
        if (string.IsNullOrWhiteSpace(folder))
        {
            return;
        }

        _isAdding = true;
        AddFolderCommand.RaiseCanExecuteChanged();
        SetNotice("Сканирую папку и читаю теги…", "Info");
        try
        {
            var existing = Tracks.Select(t => t.FilePath).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var files = await Task.Run(() => FindNewMp3Files(folder, existing));
            if (files.Count == 0)
            {
                SetNotice("В этой папке не найдено новых MP3-файлов.", "Warning");
                return;
            }

            foreach (var file in files.OrderBy(Path.GetFileNameWithoutExtension, StringComparer.CurrentCultureIgnoreCase))
            {
                AddTrackWithoutSaving(file);
            }

            if (!_folders.Contains(folder, StringComparer.OrdinalIgnoreCase))
            {
                _folders.Add(folder);
            }

            RenumberTracks();
            SelectedTrack ??= Tracks.FirstOrDefault();
            SaveLibrary();
            var folderName = Path.GetFileName(folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            SetNotice($"Добавлено треков: {files.Count}" + (string.IsNullOrEmpty(folderName) ? "." : $" · папка «{folderName}»."), "Info");
        }
        catch (Exception ex)
        {
            AppLog.Error("Could not add a music folder.", ex);
            SetNotice("Не удалось добавить папку: " + ex.Message, "Error");
        }
        finally
        {
            _isAdding = false;
            AddFolderCommand.RaiseCanExecuteChanged();
            NotifyLibraryChanged();
        }
    }

    private void ClearPlaylist()
    {
        if (Tracks.Count == 0)
        {
            return;
        }

        var choice = _dialogs.ShowChoice(
            "Очистить список музыки?",
            "Плейлист будет очищен, воспроизведение остановится. MP3-файлы на диске останутся без изменений.",
            "Очистить список",
            secondaryText: null,
            cancelText: "Отмена");
        if (choice != DialogChoice.Primary)
        {
            return;
        }

        StopPlayback();
        Tracks.Clear();
        _folders.Clear();
        SelectedTrack = null;
        RenumberTracks();
        SaveLibrary();
        SetNotice("Плейлист очищен. Файлы на диске не тронуты.", "Info");
        NotifyLibraryChanged();
        UpdateNowPlaying();
    }

    private void StopPlayback()
    {
        _timer.Stop();
        try
        {
            _player.Stop();
            _player.Close();
            _spectrum.Stop();
        }
        catch
        {
            // the player may already be closed
        }

        if (_current is not null)
        {
            _current.IsCurrent = false;
        }

        _current = null;
        IsPlaying = false;
        PositionSeconds = 0;
        DurationSeconds = 0;
        UpdateVisualizer(false);
    }

    private void LoadLibrary()
    {
        var data = _store.Load();
        _folders.AddRange(data.Folders.Where(f => !string.IsNullOrWhiteSpace(f)).Distinct(StringComparer.OrdinalIgnoreCase));
        _volume = data.Volume is > 0 and <= 1 ? data.Volume : 0.8;
        _player.Volume = _volume;
        OnPropertyChanged(nameof(Volume));
        foreach (var path in data.Tracks.Where(p => !string.IsNullOrWhiteSpace(p)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (File.Exists(path))
            {
                AddTrackWithoutSaving(path);
            }
        }

        RenumberTracks();
        SelectedTrack = Tracks.FirstOrDefault();
        NotifyLibraryChanged();
        UpdateNowPlaying();
    }

    private void AddTrackWithoutSaving(string path)
    {
        var tags = Mp3TagReader.Read(path);
        Tracks.Add(new MusicTrackViewModel(path, tags, Tracks.Count + 1));
    }

    private void RenumberTracks()
    {
        for (var i = 0; i < Tracks.Count; i++)
        {
            Tracks[i].SetIndex(i + 1);
        }

        OnPropertyChanged(nameof(NowLabel));
    }

    private void SaveLibrary()
    {
        _store.Save(new MusicLibraryData
        {
            Folders = _folders.ToList(),
            Tracks = Tracks.Select(t => t.FilePath).ToList(),
            Volume = _volume,
        });
    }

    private static List<string> FindNewMp3Files(string folder, HashSet<string> existing)
    {
        var result = new List<string>();
        var pending = new Stack<string>();
        pending.Push(folder);
        while (pending.Count > 0)
        {
            var current = pending.Pop();
            try
            {
                foreach (var file in Directory.EnumerateFiles(current))
                {
                    if (!string.Equals(Path.GetExtension(file), ".mp3", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var fullPath = Path.GetFullPath(file);
                    if (!existing.Contains(fullPath) && !result.Contains(fullPath, StringComparer.OrdinalIgnoreCase))
                    {
                        result.Add(fullPath);
                    }
                }

                foreach (var child in Directory.EnumerateDirectories(current))
                {
                    pending.Push(child);
                }
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or DirectoryNotFoundException)
            {
                // skip an inaccessible subfolder, continue with the rest of the folder
            }
        }

        return result;
    }

    private void OnMediaOpened(object? sender, EventArgs e)
    {
        try
        {
            DurationSeconds = _player.NaturalDuration.HasTimeSpan ? _player.NaturalDuration.TimeSpan.TotalSeconds : 0;
            IsPlaying = true;
            _timer.Start();
            UpdateNowPlaying();
        }
        catch (Exception ex)
        {
            AppLog.Warn("MediaOpened handler failed: " + ex.Message);
        }
    }

    private void OnMediaEnded(object? sender, EventArgs e)
    {
        try
        {
            PlayNext();
        }
        catch (Exception ex)
        {
            AppLog.Warn("MediaEnded handler failed: " + ex.Message);
        }
    }

    private void OnMediaFailed(object? sender, ExceptionEventArgs e)
    {
        IsPlaying = false;
        _timer.Stop();
        _spectrum.Stop();
        UpdateVisualizer(false);
        var title = _current?.Title ?? "трек";
        var message = e.ErrorException?.Message ?? "формат не поддерживается или файл повреждён";
        AppLog.Warn($"Media failed for \"{title}\": {message}");
        SetNotice($"Не удалось воспроизвести «{title}»: {message}", "Error");
    }

    private void OnTimerTick(object? sender, EventArgs e)
    {
        if (_current is null)
        {
            _timer.Stop();
            return;
        }

        try
        {
            var position = _player.Position.TotalSeconds;
            if (!_isSeeking && position >= 0)
            {
                PositionSeconds = position;
            }
        }
        catch
        {
            // position can briefly be unavailable while MediaPlayer changes source
        }

        UpdateVisualizer(IsPlaying);
    }

    private void UpdateVisualizer(bool active)
    {
        var bars = new double[VisualizerBarCount];
        var peak = 0.0;
        if (active)
        {
            var bands = _spectrum.GetBands();
            peak = _spectrum.PeakHz;
            for (var i = 0; i < VisualizerBarCount; i++)
            {
                bars[i] = i < bands.Length ? Math.Clamp(4 + bands[i] * 27, 4, 31) : 4;
            }
        }
        else
        {
            for (var i = 0; i < VisualizerBarCount; i++)
            {
                bars[i] = 4;
            }
        }

        _visualizerBars = bars;
        _peakHz = peak;
        OnPropertyChanged(nameof(VisualizerBars));
        OnPropertyChanged(nameof(PeakLabel));
    }

    private void UpdateNowPlaying()
    {
        OnPropertyChanged(nameof(NowLabel));
        OnPropertyChanged(nameof(NowTitle));
        OnPropertyChanged(nameof(NowArtist));
        OnPropertyChanged(nameof(NowTechLine));
    }

    private void NotifyLibraryChanged()
    {
        OnPropertyChanged(nameof(TrackCount));
        OnPropertyChanged(nameof(TracksCountText));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(HasTracks));
        CommandManager.InvalidateRequerySuggested();
    }

    private void SetNotice(string text, string kind)
    {
        NoticeKind = kind;
        NoticeText = text;
    }

    private void OnCommandError(Exception ex)
    {
        AppLog.Error("Music command failed.", ex);
        SetNotice("Ошибка плеера: " + ex.Message, "Error");
    }

    private static string FormatTime(double seconds)
    {
        if (double.IsNaN(seconds) || double.IsInfinity(seconds) || seconds < 0)
        {
            seconds = 0;
        }

        var total = (int)Math.Round(seconds);
        return $"{total / 60:00}:{total % 60:00}";
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _timer.Stop();
        try
        {
            _player.Stop();
            _player.Close();
        }
        catch
        {
            // ignore shutdown races
        }

        _spectrum.Dispose();
        SaveLibrary();
    }
}
