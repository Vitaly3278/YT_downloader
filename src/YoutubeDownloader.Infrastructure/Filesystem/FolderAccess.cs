using System.Text;
using YoutubeDownloader.Core.Platform;

namespace YoutubeDownloader.Infrastructure.Filesystem;

/// <summary>Checks whether the app can actually create files in an output directory.</summary>
public static class FolderAccess
{
    public static bool IsWritable(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        string? probe = null;
        try
        {
            var fullPath = Path.GetFullPath(path);
            Directory.CreateDirectory(fullPath);
            probe = Path.Combine(fullPath, ".ytdownloader-write-test-" + Guid.NewGuid().ToString("N"));
            using (var stream = new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose))
            {
                stream.WriteByte(0);
            }

            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
        finally
        {
            try
            {
                if (probe is not null && File.Exists(probe))
                {
                    File.Delete(probe);
                }
            }
            catch
            {
                // best effort cleanup
            }
        }
    }

    /// <summary>Writable candidates in order: current setting, Downloads, Videos, then the app's own data folder.</summary>
    public static IReadOnlyList<string> GetFallbackCandidates(string currentFolder, string dataDirectory)
    {
        var list = new List<string>();
        void Add(string? candidate)
        {
            if (string.IsNullOrWhiteSpace(candidate))
            {
                return;
            }

            if (!list.Contains(candidate!, StringComparer.OrdinalIgnoreCase) &&
                !string.Equals(candidate, currentFolder, StringComparison.OrdinalIgnoreCase))
            {
                list.Add(candidate!);
            }
        }

        try
        {
            var downloads = KnownFolders.GetDownloadsPath();
            if (!string.IsNullOrWhiteSpace(downloads))
            {
                Add(Path.Combine(downloads, "YouTube Downloader"));
            }

            var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrWhiteSpace(profile))
            {
                Add(Path.Combine(profile, "Videos", "YouTube Downloader"));
            }
        }
        catch
        {
            // fall through to the data folder
        }

        Add(Path.Combine(dataDirectory, "downloads"));
        return list;
    }
}
