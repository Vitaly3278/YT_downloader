using YoutubeDownloader.Core.Models;
using YoutubeDownloader.Infrastructure.Logging;

namespace YoutubeDownloader.Infrastructure.Storage;

public sealed class SettingsService
{
    private readonly AppPaths _paths;
    private readonly object _gate = new();
    private AppSettings _settings = new();

    public SettingsService(AppPaths paths)
    {
        _paths = paths;
        _settings = Load();
    }

    public AppSettings Settings => _settings;
    public string SettingsFile => _paths.SettingsFile;

    /// <summary>Raised after settings were changed and saved. Handlers run outside the internal lock.</summary>
    public event EventHandler? Changed;

    public void Update(Action<AppSettings> mutate)
    {
        ArgumentNullException.ThrowIfNull(mutate);
        lock (_gate)
        {
            mutate(_settings);
            _settings.Normalize();
            SaveUnlocked();
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Replace(AppSettings settings)
    {
        lock (_gate)
        {
            _settings = settings;
            _settings.Normalize();
            SaveUnlocked();
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Save()
    {
        lock (_gate)
        {
            SaveUnlocked();
        }
    }

    private AppSettings Load()
    {
        try
        {
            var loaded = AtomicJsonFile.Read<AppSettings>(_paths.SettingsFile, out var corrupted);
            if (corrupted)
            {
                BackupCorruptedFile();
                AppLog.Warn("settings.json was corrupted; default settings are used.");
            }

            var result = loaded ?? new AppSettings();
            result.Normalize();
            return result;
        }
        catch (Exception ex)
        {
            AppLog.Error("Failed to load settings; defaults are used.", ex);
            return new AppSettings();
        }
    }

    private void BackupCorruptedFile()
    {
        try
        {
            if (File.Exists(_paths.SettingsFile))
            {
                File.Move(_paths.SettingsFile, _paths.SettingsFile + ".corrupt", overwrite: true);
            }
        }
        catch
        {
            // ignore
        }
    }

    private void SaveUnlocked()
    {
        try
        {
            _paths.EnsureDataDirectory();
            AtomicJsonFile.Write(_paths.SettingsFile, _settings);
        }
        catch (Exception ex)
        {
            AppLog.Error("Failed to save settings.", ex);
        }
    }
}

