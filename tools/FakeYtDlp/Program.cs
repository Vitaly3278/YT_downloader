// Test double for yt-dlp. It mimics the JSON/progress protocol the app relies on, without touching YouTube.
// Used only for local UI/integration verification: point Settings -> Tools -> yt-dlp at a published build.
using System.Text;
using System.Text.Json;

Console.OutputEncoding = new UTF8Encoding(false);
var argv = Environment.GetCommandLineArgs().Skip(1).ToArray();

string? Flag(string name)
{
    var index = Array.IndexOf(argv, name);
    return index >= 0 && index + 1 < argv.Length ? argv[index + 1] : null;
}

bool Has(string name) => argv.Contains(name);

if (Has("--version"))
{
    Console.WriteLine("2026.12.12-fake");
    return 0;
}

var url = argv.LastOrDefault(a => a.StartsWith("http", StringComparison.OrdinalIgnoreCase)) ?? "";
var query = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
string? id = null;
try
{
    var uri = new Uri(url);
    foreach (var pair in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
    {
        var parts = pair.Split('=', 2);
        if (parts.Length == 2)
        {
            query[parts[0]] = Uri.UnescapeDataString(parts[1]);
        }
    }

    if (uri.Host.Contains("youtu.be", StringComparison.OrdinalIgnoreCase))
    {
        id = uri.AbsolutePath.Trim('/').Split('/').FirstOrDefault();
    }
    else
    {
        query.TryGetValue("v", out id);
        if (string.IsNullOrEmpty(id))
        {
            var segments = uri.AbsolutePath.Trim('/').Split('/');
            if (segments.Length > 1 && segments[0] is "shorts" or "live" or "embed")
            {
                id = segments[1];
            }
        }
    }
}
catch
{
    // leave id empty and let the fallback below apply
}

id ??= "dQw4w9WgXcQ";

if (Has("--dump-single-json"))
{
    if (Has("--flat-playlist"))
    {
        var entries = new object[]
        {
            new { id = "jNQXAC9IVRw", title = "Me at the zoo", duration = 19.0, channel = "jawed" },
            new { id = "dQw4w9WgXcQ", title = "Never Gonna Give You Up — демо", duration = 213.0, channel = "Демо-канал" },
            new { id = "demoVideo02", title = "Второй ролик демо-плейлиста: музыка для проверки", duration = 184.0, channel = "Демо-канал" },
            new { id = "bbbbbbbbbbb", title = "[Private video]" },
            new { id = "ccddddddddd", title = "Ещё один демо-ролик", duration = 65.0, channel = "Демо-канал" },
        };
        var playlist = new
        {
            _type = "playlist",
            id = query.GetValueOrDefault("list") ?? "PLdemo",
            title = "Демо-плейлист · музыка для теста",
            uploader = "Демо-канал",
            entries,
        };
        Console.WriteLine(JsonSerializer.Serialize(playlist));
        return 0;
    }

    var titles = new Dictionary<string, (string Title, double Duration, string Channel)>
    {
        ["jNQXAC9IVRw"] = ("Me at the zoo", 19, "jawed"),
        ["dQw4w9WgXcQ"] = ("Never Gonna Give You Up — демо", 213, "Демо-канал"),
        ["demoVideo02"] = ("Второй ролик демо-плейлиста: музыка для проверки", 184, "Демо-канал"),
        ["ccddddddddd"] = ("Ещё один демо-ролик", 65, "Демо-канал"),
        ["failvideo11"] = ("Недоступное демо-видео", 100, "Демо-канал"),
        ["music000001"] = ("🎵 Наутилус Помпилиус - Крылья (dermx Remix) 2026 ✨", 213, "de mus."),
    };
    if (!titles.TryGetValue(id, out var info))
    {
        info = ($"Демо-видео {id}", 90 + id.Length * 7, "Демо-канал");
    }

    var video = new
    {
        id,
        title = info.Title,
        channel = info.Channel,
        duration = info.Duration,
        is_live = false,
        formats = new object[]
        {
            new { height = 360 }, new { height = 720 }, new { height = 1080 },
        },
    };
    Console.WriteLine(JsonSerializer.Serialize(video));
    return 0;
}

// Download simulation --------------------------------------------------------------------------------
var directory = Flag("-P") ?? Environment.CurrentDirectory;
var outputTemplate = Flag("-o") ?? "video.%(ext)s";
var baseName = outputTemplate.Replace(".%(ext)s", string.Empty, StringComparison.Ordinal).Replace("%%", "%");
var isAudio = Has("-x") || Has("--audio-format");
var extension = isAudio ? ".mp3" : ".mp4";
var finalPath = Path.Combine(directory, baseName + extension);

if (id.StartsWith("fail", StringComparison.OrdinalIgnoreCase))
{
    Console.Error.WriteLine("ERROR: [youtube] " + id + ": Private video. Sign in if you've been granted access to this video");
    return 1;
}

// Transient-failure simulation for the queue auto-retry UI test: first two attempts fail with a network error.
if (id.StartsWith("flaky", StringComparison.OrdinalIgnoreCase))
{
    var marker = Path.Combine(Path.GetTempPath(), "FakeYtDlp-" + id + ".count");
    var attempt = File.Exists(marker) && int.TryParse(File.ReadAllText(marker).Trim(), out var previous) ? previous : 0;
    attempt++;
    File.WriteAllText(marker, attempt.ToString());
    if (attempt <= 2)
    {
        Console.Error.WriteLine("ERROR: Unable to download API page: <urlopen error [WinError 10054] An existing connection was forcibly closed by the remote host>");
        return 1;
    }
}

var total = 8L * 1024 * 1024;
const int steps = 10;
for (var step = 1; step <= steps; step++)
{
    await Task.Delay(170);
    var downloaded = total * step / steps;
    var percent = step * 100.0 / steps;
    var speed = signedSpeed(id);
    var eta = Math.Max(0, steps - step);
    Console.WriteLine($"PROGRESS|downloading|{downloaded}|{total}|{speed}|{eta}|{percent.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)}%");
}

Console.WriteLine($"PROGRESS|finished|{total}|{total}|NA|NA|100.0%");
Directory.CreateDirectory(directory);
try
{
    var payload = Encoding.UTF8.GetBytes($"YouTube Downloader test double\nTitle: {baseName}\nURL: {url}\nFormat: {extension}\n");
    await File.WriteAllBytesAsync(finalPath, payload);
}
catch (Exception ex)
{
    Console.Error.WriteLine("ERROR: " + ex.Message);
    return 1;
}

Console.WriteLine("FINALFILE|" + finalPath);
return 0;

// Deterministic slow/fast variation so queue screenshots can show different speeds and ETAs.
long signedSpeed(string videoId)
{
    var hash = Math.Abs(videoId.GetHashCode(StringComparison.Ordinal));
    return 1_400_000 + hash % 3_200_000;
}
