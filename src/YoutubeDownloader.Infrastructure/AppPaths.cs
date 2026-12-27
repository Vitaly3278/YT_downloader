namespace YoutubeDownloader.Infrastructure;

/// <summary>All writable locations used by the app. The env var override is also used by tests and portable runs.</summary>
public sealed class AppPaths
{
    public const string DataDirectoryEnvVar = "YTUBEDOWNLOADER_DATA_DIR";

    public AppPaths(string? dataDirectory = null)
    {
        if (string.IsNullOrWhiteSpace(dataDirectory))
        {
            dataDirectory = Environment.GetEnvironmentVariable(DataDirectoryEnvVar);
        }

        if (string.IsNullOrWhiteSpace(dataDirectory))
        {
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            dataDirectory = Path.Combine(local, "YouTubeDownloader");
        }

        DataDirectory = Path.GetFullPath(dataDirectory);
    }

    public string DataDirectory { get; }
    public string ToolsDirectory => Path.Combine(DataDirectory, "tools");
    public string LogsDirectory => Path.Combine(DataDirectory, "logs");
    public string TempDirectory => Path.Combine(DataDirectory, "temp");
    public string SettingsFile => Path.Combine(DataDirectory, "settings.json");
    public string HistoryFile => Path.Combine(DataDirectory, "history.json");
    public string QueueFile => Path.Combine(DataDirectory, "queue.json");
    public string MusicFile => Path.Combine(DataDirectory, "music.json");

    /// <summary>
    /// Portable runs keep their existing "data" folder next to the executable (or the legacy
    /// %LOCALAPPDATA%\YouTubeDownloader folder when that is where their data already lives).
    /// An installed layout (marked by "installed.marker") puts writable data in %LOCALAPPDATA%\YouTubeDownloader\data.
    /// The env override still wins (tests / advanced runs), with %TEMP% as the last resort.
    /// </summary>
    public static AppPaths CreateDefault()
    {
        var configured = Environment.GetEnvironmentVariable(DataDirectoryEnvVar);
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return new AppPaths(configured);
        }

        var candidates = new List<string>();
        var baseDir = AppContext.BaseDirectory;
        var portable = Path.Combine(baseDir, "data");
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var localRoot = string.IsNullOrWhiteSpace(local) ? "" : Path.Combine(local, "YouTubeDownloader");
        var installed = File.Exists(Path.Combine(baseDir, "installed.marker"));
        if (installed && localRoot.Length > 0)
        {
            candidates.Add(Path.Combine(localRoot, "data"));
        }
        else
        {
            bool portableHasData;
            try
            {
                portableHasData = Directory.Exists(portable) && Directory.EnumerateFileSystemEntries(portable).Any();
            }
            catch
            {
                portableHasData = false;
            }

            var localHasSettings = localRoot.Length > 0 && File.Exists(Path.Combine(localRoot, "settings.json"));
            if (portableHasData || !localHasSettings)
            {
                candidates.Add(portable);
            }

            if (localRoot.Length > 0)
            {
                candidates.Add(localRoot);
            }

            if (!portableHasData && localHasSettings)
            {
                candidates.Add(portable);
            }
        }

        candidates.Add(Path.Combine(Path.GetTempPath(), "YouTubeDownloader"));

        foreach (var candidate in candidates)
        {
            try
            {
                Directory.CreateDirectory(candidate);
                var probe = Path.Combine(candidate, ".write-test-" + Guid.NewGuid().ToString("N"));
                File.WriteAllText(probe, "ok");
                File.Delete(probe);
                return new AppPaths(candidate);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
            {
                // try the next location
            }
        }

        return new AppPaths(candidates[^1]);
    }

    public void EnsureDataDirectory() => Directory.CreateDirectory(DataDirectory);
    public void EnsureToolsDirectory() => Directory.CreateDirectory(ToolsDirectory);
    public void EnsureLogsDirectory() => Directory.CreateDirectory(LogsDirectory);
}
