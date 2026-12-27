using YoutubeDownloader.Core.Platform;

namespace YoutubeDownloader.Core.Models;

public sealed class AppSettings
{
    public static readonly int[] ValidMp3Bitrates = { 128, 192, 256, 320 };
    public const string DefaultTemplate = "{title} [{id}]";

    public string DefaultOutputFolder { get; set; } = GetDefaultFolder();
    public DownloadFormat DefaultFormat { get; set; } = DownloadFormat.Mp4;
    public VideoQuality DefaultMp4Quality { get; set; } = VideoQuality.P1080;
    public int DefaultMp3Bitrate { get; set; } = 320;
    public CodecPreference CodecPreference { get; set; } = CodecPreference.Compatible;
    public int ConcurrentDownloads { get; set; } = 2;
    public bool AutoPauseEnabled { get; set; }
    public int AutoPauseEvery { get; set; } = 2;
    public int AutoPauseSeconds { get; set; } = 180;
    public string FilenameTemplate { get; set; } = DefaultTemplate;
    public bool EmbedThumbnail { get; set; } = true;
    public bool EmbedMetadata { get; set; } = true;
    public bool PlaylistSubfolder { get; set; } = true;
    public string Theme { get; set; } = "System";
    public bool NotificationsEnabled { get; set; } = true;
    public bool MinimizeToTray { get; set; }
    public string EqualizerStyle { get; set; } = "Neon";
    public string CookiesFilePath { get; set; } = "";
    public string YtDlpPath { get; set; } = "";
    public string FfmpegPath { get; set; } = "";
    public bool HasCompletedOnboarding { get; set; }
    public int HistoryLimit { get; set; } = 300;
    public int PlaylistWarningThreshold { get; set; } = 300;

    public static string GetDefaultFolder()
    {
        var downloads = KnownFolders.GetDownloadsPath();
        if (string.IsNullOrWhiteSpace(downloads))
        {
            downloads = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        }

        return Path.Combine(downloads, "YouTube Downloader");
    }

    /// <summary>Guards values loaded from disk against nonsense, so a hand-edited file cannot break the app.</summary>
    public void Normalize()
    {
        if (string.IsNullOrWhiteSpace(DefaultOutputFolder))
        {
            DefaultOutputFolder = GetDefaultFolder();
        }

        ConcurrentDownloads = Math.Clamp(ConcurrentDownloads, 1, 4);
        AutoPauseEvery = Math.Clamp(AutoPauseEvery, 1, 20);
        AutoPauseSeconds = Math.Clamp(AutoPauseSeconds, 10, 300);
        DefaultMp3Bitrate = NearestBitrate(DefaultMp3Bitrate);
        if (!Enum.IsDefined(DefaultFormat))
        {
            DefaultFormat = DownloadFormat.Mp4;
        }

        if (!Enum.IsDefined(DefaultMp4Quality))
        {
            DefaultMp4Quality = VideoQuality.P1080;
        }

        if (!Enum.IsDefined(CodecPreference))
        {
            CodecPreference = CodecPreference.Compatible;
        }

        FilenameTemplate = string.IsNullOrWhiteSpace(FilenameTemplate) ? DefaultTemplate : FilenameTemplate.Trim();
        Theme = Theme is "Light" or "Dark" ? Theme : "System";
        EqualizerStyle = EqualizerStyle is "Retro" or "Mirror" ? EqualizerStyle : "Neon";
        HistoryLimit = Math.Clamp(HistoryLimit, 50, 2000);
        PlaylistWarningThreshold = Math.Clamp(PlaylistWarningThreshold, 10, 5000);
        CookiesFilePath ??= "";
        YtDlpPath ??= "";
        FfmpegPath ??= "";
    }

    public static int NearestBitrate(int value)
    {
        var best = ValidMp3Bitrates[0];
        foreach (var candidate in ValidMp3Bitrates)
        {
            if (Math.Abs(candidate - value) < Math.Abs(best - value))
            {
                best = candidate;
            }
        }

        return best;
    }

    public AppSettings Clone() => (AppSettings)MemberwiseClone();
}
