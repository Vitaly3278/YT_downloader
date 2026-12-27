// Verification-only shim: forwards yt-dlp's CLI to the pure-Python yt-dlp module.
// Needed in the sandbox where the PyInstaller one-file yt-dlp.exe cannot unpack itself.
// Not part of the shipped application.
using System.Diagnostics;
using System.Text;

Console.OutputEncoding = new UTF8Encoding(false);
const string python = @"C:\Users\user\AppData\Local\Programs\Python\Python315\python.exe";
const string pylib = @"C:\Users\user\Documents\Youtube downloader\.tools\pylib";
const string tempDir = @"C:\Users\user\Documents\Youtube downloader\.testdata\pytmp";

Directory.CreateDirectory(tempDir);
var startInfo = new ProcessStartInfo
{
    FileName = python,
    UseShellExecute = false,
    CreateNoWindow = false,
};
startInfo.ArgumentList.Add("-m");
startInfo.ArgumentList.Add("yt_dlp");
foreach (var argument in args)
{
    startInfo.ArgumentList.Add(argument);
}

var existingPythonPath = Environment.GetEnvironmentVariable("PYTHONPATH") ?? string.Empty;
startInfo.Environment["PYTHONPATH"] = existingPythonPath.Length == 0 ? pylib : pylib + ";" + existingPythonPath;
startInfo.Environment["PYTHONUTF8"] = "1";
startInfo.Environment["PYTHONIOENCODING"] = "utf-8";
startInfo.Environment["TMP"] = tempDir;
startInfo.Environment["TEMP"] = tempDir;

using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("Could not start Python.");
await process.WaitForExitAsync();
return process.ExitCode;
