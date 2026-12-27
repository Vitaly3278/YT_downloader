using System;
using System.Diagnostics;
using System.IO;
using YoutubeDownloader.Infrastructure.Logging;

namespace YoutubeDownloader.App.Services;

public static class ShellOpen
{
    public static void OpenFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AppLog.Error("Could not open file: " + path, ex);
        }
    }

    public static void OpenFolder(string? directory, string? selectedFile = null)
    {
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
        {
            return;
        }

        try
        {
            var start = new ProcessStartInfo
            {
                FileName = "explorer.exe",
                UseShellExecute = true,
                Arguments = selectedFile is not null && File.Exists(selectedFile)
                    ? $"/select,\"{selectedFile}\""
                    : $"\"{directory}\"",
            };
            Process.Start(start);
        }
        catch (Exception ex)
        {
            AppLog.Error("Could not open folder: " + directory, ex);
        }
    }
}
