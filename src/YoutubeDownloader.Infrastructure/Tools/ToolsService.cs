using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http;
using YoutubeDownloader.Core.Formatting;
using YoutubeDownloader.Core.Models;
using YoutubeDownloader.Infrastructure.Logging;
using YoutubeDownloader.Infrastructure.Processes;

namespace YoutubeDownloader.Infrastructure.Tools;

/// <summary>Finds, checks, downloads and updates the two external executables the app relies on.</summary>
public sealed class ToolsService
{
    public const string YtDlpUrl = "https://github.com/yt-dlp/yt-dlp/releases/latest/download/yt-dlp.exe";
    public const string FfmpegUrl = "https://github.com/BtbN/FFmpeg-Builds/releases/download/latest/ffmpeg-master-latest-win64-gpl.zip";

    private static readonly HttpClient Http = CreateHttpClient();
    private readonly AppPaths _paths;
    private readonly ProcessRunner _runner;

    public ToolsService(AppPaths paths, ProcessRunner runner)
    {
        _paths = paths;
        _runner = runner;
    }

    public AppPaths Paths => _paths;

    /// <summary>
    /// Explicit settings win, then tools next to the data/app, then PATH.
    /// When our managed one-file yt-dlp.exe is present and the Python module fallback was installed,
    /// the Python mode is preferred: it does not depend on PyInstaller being able to extract itself.
    /// </summary>
    public ToolPaths Resolve(string? configuredYtDlp, string? configuredFfmpeg)
    {
        var ffmpeg = ResolveOne(configuredFfmpeg, "ffmpeg.exe", "ffmpeg");
        var classicYtDlp = ResolveOne(configuredYtDlp, "yt-dlp.exe", "yt-dlp");
        var temp = PrepareTempDirectory();
        var tempEnvironment = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["TMP"] = temp,
            ["TEMP"] = temp,
        };

        if (string.IsNullOrWhiteSpace(configuredYtDlp))
        {
            var pythonMode = TryResolvePythonMode(ffmpeg, tempEnvironment);
            if (pythonMode is not null && (classicYtDlp is null || IsManagedClassicExe(classicYtDlp)))
            {
                return pythonMode;
            }
        }

        return new ToolPaths(classicYtDlp, ffmpeg, null, classicYtDlp is null ? null : tempEnvironment);
    }

    public ToolPaths Resolve(AppSettings settings) => Resolve(settings.YtDlpPath, settings.FfmpegPath);

    public async Task<ToolStatus> CheckAsync(ToolPaths tools, CancellationToken cancellationToken = default)
    {
        string? ytDlpVersion = null;
        string? ffmpegVersion = null;
        var ytDlpOk = false;
        var ffmpegOk = false;

        if (!string.IsNullOrEmpty(tools.YtDlpPath) && File.Exists(tools.YtDlpPath))
        {
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(TimeSpan.FromSeconds(20));
                var versionArgs = new List<string>();
                if (tools.YtDlpPrefixArgs is not null)
                {
                    versionArgs.AddRange(tools.YtDlpPrefixArgs);
                }

                versionArgs.Add("--version");
                var result = await _runner.RunAsync(tools.YtDlpPath, versionArgs, null, timeout.Token, tools.YtDlpEnvironment).ConfigureAwait(false);
                if (result.ExitCode == 0)
                {
                    ytDlpVersion = FirstLine(result.StandardOutput) ?? "установлен";
                    ytDlpOk = true;
                }
            }
            catch (OperationCanceledException)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
            }
            catch (Exception ex)
            {
                AppLog.Warn("yt-dlp check failed: " + ex.Message);
            }
        }

        if (!string.IsNullOrEmpty(tools.FfmpegPath) && File.Exists(tools.FfmpegPath))
        {
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(TimeSpan.FromSeconds(20));
                var result = await _runner.RunAsync(tools.FfmpegPath, new[] { "-version" }, null, timeout.Token).ConfigureAwait(false);
                if (result.ExitCode == 0)
                {
                    var line = FirstLine(result.StandardOutput);
                    ffmpegVersion = line is null ? "установлен" : line.Length > 96 ? line[..96] : line;
                    ffmpegOk = true;
                }
            }
            catch (OperationCanceledException)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
            }
            catch (Exception ex)
            {
                AppLog.Warn("ffmpeg check failed: " + ex.Message);
            }
        }

        return new ToolStatus(ytDlpOk, tools.YtDlpPath, ytDlpVersion, ffmpegOk, tools.FfmpegPath, ffmpegVersion);
    }

    public async Task<string> InstallYtDlpAsync(IProgress<string>? progress = null, CancellationToken cancellationToken = default)
    {
        _paths.EnsureToolsDirectory();
        var target = Path.Combine(_paths.ToolsDirectory, "yt-dlp.exe");
        var temp = target + ".download";
        Exception? exeError = null;
        var exeReady = false;
        try
        {
            await DownloadToFileAsync(YtDlpUrl, temp, "yt-dlp", progress, cancellationToken).ConfigureAwait(false);
            File.Move(temp, target, overwrite: true);
            exeReady = true;
            AppLog.Info("yt-dlp executable installed: " + target);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            exeError = ex;
            AppLog.Warn("yt-dlp executable download failed; Python mode will be attempted: " + ex.Message);
        }
        finally
        {
            TryDelete(temp);
        }

        var python = await EnsurePythonYtDlpAsync(progress, cancellationToken).ConfigureAwait(false);
        if (python is not null && (!exeReady || IsManagedClassicExe(target)))
        {
            return python;
        }

        if (exeReady)
        {
            return target;
        }

        throw new InvalidOperationException(
            "Не удалось установить yt-dlp. " + (exeError?.Message ?? "Файл не скачан, Python-режим недоступен.") +
            " Установите Python 3.10+ или скачайте рабочий yt-dlp.exe вручную и укажите путь к нему.");
    }

    /// <summary>
    /// Installs the official yt-dlp wheel from PyPI next to the tools and remembers a working Python interpreter.
    /// This is the fallback for machines where the PyInstaller one-file exe cannot create its temporary directory.
    /// Returns the interpreter path or null when Python is unavailable / installation failed.
    /// </summary>
    public async Task<string?> EnsurePythonYtDlpAsync(IProgress<string>? progress = null, CancellationToken cancellationToken = default)
    {
        var candidates = FindPythonCandidates();
        if (candidates.Count == 0)
        {
            AppLog.Warn("Python was not found; Python-mode yt-dlp is unavailable.");
            return null;
        }

        var moduleDirectory = Path.Combine(_paths.ToolsDirectory, "ytdlp_py");
        var marker = Path.Combine(moduleDirectory, "yt_dlp", "__main__.py");
        var pythonMarker = Path.Combine(moduleDirectory, "python_path.txt");
        if (File.Exists(marker) && File.Exists(pythonMarker))
        {
            var saved = File.ReadAllText(pythonMarker).Trim();
            if (saved.Length > 0 && File.Exists(saved))
            {
                return saved;
            }
        }

        progress?.Report("yt-dlp (Python-режим): скачиваю официальный модуль с PyPI…");
        var temp = PrepareTempDirectory();
        var environment = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["TMP"] = temp,
            ["TEMP"] = temp,
        };

        foreach (var python in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                if (!File.Exists(marker))
                {
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    timeout.CancelAfter(TimeSpan.FromMinutes(5));
                    var result = await _runner.RunAsync(
                        python,
                        new[] { "-c", PythonModuleInstallScript, moduleDirectory },
                        null,
                        timeout.Token,
                        environment).ConfigureAwait(false);
                    if (result.ExitCode != 0 || !File.Exists(marker))
                    {
                        AppLog.Warn($"Python-mode yt-dlp install with '{python}' failed: {ShortError(result.StandardError + " " + result.StandardOutput)}");
                        continue;
                    }
                }

                Directory.CreateDirectory(moduleDirectory);
                File.WriteAllText(pythonMarker, python);
                AppLog.Info($"yt-dlp Python module is ready (python: {python}, module: {moduleDirectory}).");
                progress?.Report("yt-dlp готов в Python-режиме.");
                return python;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                AppLog.Warn($"Python-mode yt-dlp install with '{python}' failed: {ex.Message}");
            }
        }

        return null;
    }

    public async Task<string> InstallFfmpegAsync(IProgress<string>? progress = null, CancellationToken cancellationToken = default)
    {
        _paths.EnsureToolsDirectory();
        var archive = Path.Combine(_paths.ToolsDirectory, "ffmpeg-download.zip");
        var target = Path.Combine(_paths.ToolsDirectory, "ffmpeg.exe");
        var probeTarget = Path.Combine(_paths.ToolsDirectory, "ffprobe.exe");
        try
        {
            await DownloadToFileAsync(FfmpegUrl, archive, "ffmpeg", progress, cancellationToken).ConfigureAwait(false);
            progress?.Report("ffmpeg: распаковка…");
            using var zip = ZipFile.OpenRead(archive);
            var extracted = 0;
            foreach (var entry in zip.Entries)
            {
                var name = Path.GetFileName(entry.FullName);
                if (!name.Equals("ffmpeg.exe", StringComparison.OrdinalIgnoreCase) &&
                    !name.Equals("ffprobe.exe", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var destination = name.Equals("ffmpeg.exe", StringComparison.OrdinalIgnoreCase) ? target : probeTarget;
                var temp = destination + ".extract";
                try
                {
                    entry.ExtractToFile(temp, overwrite: true);
                    File.Move(temp, destination, overwrite: true);
                    extracted++;
                }
                finally
                {
                    TryDelete(temp);
                }
            }

            if (extracted < 2 || !File.Exists(target))
            {
                throw new InvalidDataException("В скачанном архиве ffmpeg не нашлось нужных файлов.");
            }

            AppLog.Info("ffmpeg installed: " + target);
            return target;
        }
        finally
        {
            TryDelete(archive);
        }
    }

    private async Task DownloadToFileAsync(
        string url,
        string destination,
        string label,
        IProgress<string>? progress,
        CancellationToken cancellationToken)
    {
        var failures = new List<string>();

        // 1. Normal path: built-in HttpClient. Works on most machines, but some VPN/proxy/TLS stacks reject it.
        try
        {
            await DownloadWithHttpClientAsync(url, destination, label, progress, cancellationToken).ConfigureAwait(false);
            return;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            TryDelete(destination);
            throw;
        }
        catch (Exception ex)
        {
            failures.Add("HttpClient: " + ShortError(ex.Message));
            AppLog.Warn($"{label}: built-in HTTP download failed ({ex.Message}); trying fallback tools.");
            TryDelete(destination);
        }

        progress?.Report($"{label}: прямое подключение не сработало, пробую резервный способ…");

        // 2. Fallbacks: system tools with their own TLS stacks, then Python's OpenSSL if it is installed.
        var fallbacks = new (string Name, Func<string, string, CancellationToken, Task<bool>> Run)[]
        {
            ("PowerShell", TryDownloadWithPowerShellAsync),
            ("curl", TryDownloadWithCurlAsync),
            ("Python", TryDownloadWithPythonAsync),
        };

        foreach (var fallback in fallbacks)
        {
            cancellationToken.ThrowIfCancellationRequested();
            TryDelete(destination);
            try
            {
                if (await fallback.Run(url, destination, cancellationToken).ConfigureAwait(false) &&
                    File.Exists(destination) &&
                    new FileInfo(destination).Length > 0)
                {
                    var size = new FileInfo(destination).Length;
                    progress?.Report($"{label}: загрузка завершена ({DisplayFormatting.FormatBytes(size)})");
                    AppLog.Info($"{label}: downloaded via {fallback.Name} fallback ({size} bytes).");
                    return;
                }

                failures.Add(fallback.Name + ": не сработал");
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                TryDelete(destination);
                throw;
            }
            catch (Exception ex)
            {
                failures.Add(fallback.Name + ": " + ShortError(ex.Message));
                AppLog.Warn($"{label}: {fallback.Name} fallback failed: {ex.Message}");
            }
        }

        TryDelete(destination);
        throw new InvalidOperationException(
            $"Не удалось скачать {label}. Ни один способ загрузки не сработал: {string.Join(" | ", failures)}. " +
            "Проверьте VPN/прокси и повторите попытку либо скачайте файл вручную с сайта проекта и укажите путь к нему кнопкой «Указать путь…».");
    }

    private async Task DownloadWithHttpClientAsync(
        string url,
        string destination,
        string label,
        IProgress<string>? progress,
        CancellationToken cancellationToken)
    {
        using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var total = response.Content.Headers.ContentLength;
        await using var input = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using var output = new FileStream(destination, FileMode.Create, FileAccess.Write, FileShare.None, 131072, useAsync: true);
        var buffer = new byte[131072];
        long done = 0;
        var lastReport = Stopwatch.StartNew();
        while (true)
        {
            var read = await input.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            done += read;
            if (lastReport.ElapsedMilliseconds >= 350)
            {
                lastReport.Restart();
                progress?.Report(total is > 0
                    ? $"{label}: {DisplayFormatting.FormatBytes(done)} из {DisplayFormatting.FormatBytes(total.Value)}"
                    : $"{label}: {DisplayFormatting.FormatBytes(done)}");
            }
        }

        progress?.Report($"{label}: загрузка завершена ({DisplayFormatting.FormatBytes(done)})");
    }

    private async Task<bool> TryDownloadWithPowerShellAsync(string url, string destination, CancellationToken cancellationToken)
    {
        var system = Environment.GetFolderPath(Environment.SpecialFolder.System);
        var executable = Path.Combine(system, "WindowsPowerShell", "v1.0", "powershell.exe");
        if (!File.Exists(executable))
        {
            return false;
        }

        var script =
            "$ErrorActionPreference='Stop';" +
            "[Net.ServicePointManager]::SecurityProtocol=[Net.SecurityProtocolType]::Tls12;" +
            "Invoke-WebRequest -UseBasicParsing -Uri " + PowerShellQuote(url) +
            " -OutFile " + PowerShellQuote(destination) + " -TimeoutSec 900";
        return await RunFallbackProcessAsync(
            executable,
            new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", script },
            destination,
            cancellationToken).ConfigureAwait(false);
    }

    private Task<bool> TryDownloadWithCurlAsync(string url, string destination, CancellationToken cancellationToken)
    {
        var executable = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "curl.exe");
        if (!File.Exists(executable))
        {
            return Task.FromResult(false);
        }

        return RunFallbackProcessAsync(
            executable,
            new[] { "-L", "--fail", "--silent", "--show-error", "--retry", "3", "--connect-timeout", "30", "-o", destination, url },
            destination,
            cancellationToken);
    }

    private async Task<bool> TryDownloadWithPythonAsync(string url, string destination, CancellationToken cancellationToken)
    {
        const string script =
            "import sys, shutil, urllib.request\n" +
            "request = urllib.request.Request(sys.argv[1], headers={'User-Agent': 'YouTubeDownloader/1.0'})\n" +
            "with urllib.request.urlopen(request, timeout=180) as response, open(sys.argv[2], 'wb') as output:\n" +
            "    shutil.copyfileobj(response, output, 1048576)\n";

        foreach (var python in FindPythonCandidates())
        {
            if (await RunFallbackProcessAsync(python, new[] { "-c", script, url, destination }, destination, cancellationToken).ConfigureAwait(false))
            {
                return true;
            }
        }

        return false;
    }

    private async Task<bool> RunFallbackProcessAsync(
        string executable,
        IEnumerable<string> arguments,
        string destination,
        CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(25));
        ProcessResult result;
        try
        {
            result = await _runner.RunAsync(executable, arguments, null, timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            AppLog.Warn("Fallback downloader timed out: " + executable);
            return false;
        }

        if (result.ExitCode != 0)
        {
            var error = FirstLine(result.StandardError) ?? FirstLine(result.StandardOutput) ?? $"exit code {result.ExitCode}";
            AppLog.Warn($"Fallback {Path.GetFileName(executable)} exited with {result.ExitCode}: {ShortError(error)}");
            return false;
        }

        return File.Exists(destination) && new FileInfo(destination).Length > 0;
    }

    private List<string> FindPythonCandidates()
    {
        var result = new List<string>();
        foreach (var name in new[] { "python.exe", "python3.exe" })
        {
            var fromPath = ResolveOne(null, name, name);
            if (fromPath is not null)
            {
                result.Add(fromPath);
            }
        }

        try
        {
            var programs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Python");
            if (Directory.Exists(programs))
            {
                foreach (var directory in Directory.GetDirectories(programs).OrderByDescending(d => d, StringComparer.OrdinalIgnoreCase))
                {
                    var candidate = Path.Combine(directory, "python.exe");
                    if (File.Exists(candidate))
                    {
                        result.Add(candidate);
                    }
                }
            }
        }
        catch
        {
            // optional discovery only
        }

        return result.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static string PowerShellQuote(string value) => "'" + value.Replace("'", "''") + "'";

    private static string ShortError(string? message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return "неизвестная ошибка";
        }

        var text = message.Replace('\r', ' ').Replace('\n', ' ').Trim();
        return text.Length <= 220 ? text : text[..220].TrimEnd() + "…";
    }

    private const string PythonModuleInstallScript =
        "import sys, json, io, os, zipfile, urllib.request\n" +
        "target = sys.argv[1]\n" +
        "info = json.load(urllib.request.urlopen('https://pypi.org/pypi/yt-dlp/json', timeout=60))\n" +
        "wheels = [f for f in info['urls'] if f['packagetype'] == 'bdist_wheel' and f['filename'].endswith('.whl')]\n" +
        "if not wheels: raise SystemExit('no wheel')\n" +
        "request = urllib.request.Request(wheels[0]['url'], headers={'User-Agent': 'YouTubeDownloader/1.0'})\n" +
        "blob = urllib.request.urlopen(request, timeout=180).read()\n" +
        "os.makedirs(target, exist_ok=True)\n" +
        "with zipfile.ZipFile(io.BytesIO(blob)) as archive: archive.extractall(target)\n" +
        "print(wheels[0]['filename'])\n";

    private string PrepareTempDirectory()
    {
        var temp = _paths.TempDirectory;
        try
        {
            Directory.CreateDirectory(temp);
        }
        catch (Exception ex)
        {
            AppLog.Warn("Could not create the tools temp directory: " + ex.Message);
        }

        return temp;
    }

    private ToolPaths? TryResolvePythonMode(string? ffmpeg, Dictionary<string, string> baseEnvironment)
    {
        var moduleDirectory = Path.Combine(_paths.ToolsDirectory, "ytdlp_py");
        if (!File.Exists(Path.Combine(moduleDirectory, "yt_dlp", "__main__.py")))
        {
            return null;
        }

        string? python = null;
        try
        {
            var pythonMarker = Path.Combine(moduleDirectory, "python_path.txt");
            if (File.Exists(pythonMarker))
            {
                var saved = File.ReadAllText(pythonMarker).Trim();
                if (saved.Length > 0 && File.Exists(saved))
                {
                    python = saved;
                }
            }
        }
        catch
        {
            // fall through to PATH / common locations discovery
        }

        python ??= FindPythonCandidates().FirstOrDefault();
        if (python is null)
        {
            return null;
        }

        var environment = new Dictionary<string, string>(baseEnvironment, StringComparer.OrdinalIgnoreCase)
        {
            ["PYTHONPATH"] = moduleDirectory,
        };
        return new ToolPaths(python, ffmpeg, new[] { "-m", "yt_dlp" }, environment);
    }

    private bool IsManagedClassicExe(string path)
    {
        try
        {
            var managed = Path.Combine(_paths.ToolsDirectory, "yt-dlp.exe");
            return string.Equals(Path.GetFullPath(path), Path.GetFullPath(managed), StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private string? ResolveOne(string? configured, string exeName, string bareName)
    {
        if (!string.IsNullOrWhiteSpace(configured))
        {
            if (File.Exists(configured))
            {
                return Path.GetFullPath(configured);
            }

            AppLog.Warn($"Configured {exeName} was not found: {configured}");
        }

        var candidates = new List<string>
        {
            Path.Combine(_paths.ToolsDirectory, exeName),
            Path.Combine(AppContext.BaseDirectory, "tools", exeName),
            Path.Combine(AppContext.BaseDirectory, exeName),
        };

        foreach (var candidate in candidates)
        {
            if (File.Exists(candidate))
            {
                return Path.GetFullPath(candidate);
            }
        }

        var pathVariable = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (var directory in pathVariable.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var trimmed = directory.Trim('"');
            if (trimmed.Length == 0)
            {
                continue;
            }

            foreach (var name in new[] { exeName, bareName })
            {
                try
                {
                    var candidate = Path.Combine(trimmed, name);
                    if (File.Exists(candidate))
                    {
                        return Path.GetFullPath(candidate);
                    }
                }
                catch
                {
                    // malformed PATH entries are ignored
                }
            }
        }

        return null;
    }

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("YouTubeDownloader/1.0 (Windows; .NET 8)");
        return client;
    }

    private static string? FirstLine(string text)
    {
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            return line;
        }

        return null;
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // best effort
        }
    }
}
