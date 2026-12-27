using System.Text;
using YoutubeDownloader.Core.Models;

namespace YoutubeDownloader.Core.Errors;

/// <summary>
/// Converts noisy yt-dlp output into short Russian explanations with an actionable hint.
/// The original tail is kept for logs only.
/// </summary>
public static class ErrorClassifier
{
    public static DownloadError Classify(string? output, int exitCode)
    {
        var text = output ?? string.Empty;
        var lower = text.ToLowerInvariant();

        DownloadError Make(ErrorCategory category, string title, string message) =>
            new(category, title, message, TechnicalTail(text));

        // --- Access restrictions -------------------------------------------------------------
        if (Has(lower, "sign in to confirm your age", "age-restricted", "age restricted", "inappropriate for some users", "confirm your age"))
        {
            return Make(
                ErrorCategory.AgeRestricted,
                "Нужно подтвердить возраст",
                "Видео имеет возрастное ограничение. Укажите cookies-файл вошедшего в аккаунт браузера в разделе «Настройки → Дополнительно» и повторите попытку.");
        }

        if (Has(lower,
                "not available in your country", "not available in your region", "blocked it in your country",
                "blocked in your country", "geo restricted", "geo-restricted", "geo restriction"))
        {
            return Make(
                ErrorCategory.RegionBlocked,
                "Видео недоступно в вашем регионе",
                "Автор или YouTube ограничили показ ролика в вашей стране. Обойти это ограничение средствами приложения нельзя.");
        }

        if (Has(lower, "members-only", "members only", "join this channel", "channel's members", "available to this channel's members"))
        {
            return Make(
                ErrorCategory.Unavailable,
                "Доступно только участникам канала",
                "Это видео видят только подписчики канала. Укажите cookies аккаунта с активной подпиской и повторите попытку.");
        }

        if (Has(lower, "private video", "this video is private", "video is private"))
        {
            return Make(
                ErrorCategory.Unavailable,
                "Видео приватное",
                "Автор ограничил доступ к этому видео. Без доступа к аккаунту автора его скачать нельзя.");
        }

        if ((Has(lower, "confirm you're not a bot", "confirm you’re not a bot", "not a bot", "sign in to confirm") && !Has(lower, "sign in to confirm your age")))
        {
            return Make(
                ErrorCategory.AuthenticationRequired,
                "Нужна авторизация",
                "YouTube просит подтвердить, что вы не робот. Укажите cookies-файл в разделе «Настройки → Дополнительно» и повторите попытку.");
        }

        if (Has(lower, "login required", "please sign in", "sign in if you've been granted access", "use --cookies", "cookies-from-browser", "this video requires login"))
        {
            return Make(
                ErrorCategory.AuthenticationRequired,
                "Требуется вход в аккаунт",
                "YouTube требует авторизацию для этого ролика. Укажите cookies-файл в настройках и повторите попытку.");
        }

        if (Has(lower,
                "video unavailable", "this video is unavailable", "this video has been removed",
                "has been removed by the uploader", "account associated with this video has been terminated",
                "this video does not exist", "the video has been deleted", "video has been deleted",
                "no longer available", "copyright claim"))
        {
            return Make(
                ErrorCategory.Unavailable,
                "Видео недоступно",
                "Ролик удалён, скрыт автором или недоступен. Проверьте ссылку в браузере.");
        }

        // --- Tools ----------------------------------------------------------------------------
        if (Has(lower, "ffmpeg") && Has(lower, "not found", "not installed", "is not installed", "could not find", "no such file", "not configured", "ffmpeg-location", "not available"))
        {
            return Make(
                ErrorCategory.MissingTool,
                "Не найден ffmpeg",
                "Без ffmpeg нельзя склеить MP4 или конвертировать MP3. Установите его в разделе «Настройки → Инструменты».");
        }

        if (Has(lower, "ffmpeg") && Has(lower, "conversion failed", "postprocessing", "post-processing", "error opening", "error while opening", "failed to convert", "unable to convert"))
        {
            return Make(
                ErrorCategory.ConversionFailed,
                "Ошибка обработки файла",
                "Не удалось склеить или конвертировать файл. Попробуйте другое качество или режим совместимости.");
        }

        // --- Formats / outdated extractor -----------------------------------------------------
        if (Has(lower, "requested format is not available", "requested format is not available for this video"))
        {
            return Make(
                ErrorCategory.FormatUnavailable,
                "Выбранный формат недоступен",
                "У этого ролика нет выбранного качества. Укажите другое качество или режим «Максимальное качество» и повторите попытку.");
        }

        if (Has(lower,
                "unable to extract", "failed to extract", "no video formats found", "no video formats",
                "unsupported url", "is not a valid url", "unable to recognize"))
        {
            return Make(
                ErrorCategory.OutdatedTool,
                "YouTube не отдал данные о видео",
                "Возможно, yt-dlp устарел после изменения защиты YouTube. Обновите его в разделе «Настройки → Инструменты» и повторите попытку.");
        }

        if (Has(lower, "unable to download", "no such file") && Has(lower, "yt-dlp", "youtube-dl"))
        {
            return Make(
                ErrorCategory.MissingTool,
                "Не найден yt-dlp",
                "Установите yt-dlp в разделе «Настройки → Инструменты».");
        }

        // --- Network --------------------------------------------------------------------------
        if (Has(lower, "http error 429", "too many requests", "rate limit", "ratelimit"))
        {
            return Make(
                ErrorCategory.Network,
                "YouTube временно ограничил запросы",
                "Слишком много запросов подряд (ошибка 429). Подождите несколько минут, уменьшите число одновременных загрузок и повторите.");
        }

        if (Has(lower, "http error 403", "403: forbidden", "forbidden"))
        {
            return Make(
                ErrorCategory.Network,
                "YouTube отклонил запрос",
                "Сервер вернул ошибку 403. Попробуйте позже; если ошибка повторяется, укажите cookies-файл в настройках.");
        }

        if (Has(lower,
                "timed out", "timeout", "temporary failure in name resolution", "getaddrinfo failed",
                "name or service not known", "connection reset", "connection refused", "connection aborted",
                "connection error", "network is unreachable", "no route to host", "remote end closed connection",
                "urlopen error", "http error 5", "unable to download webpage", "transport error", "ssl:", "eof occurred",
                "unable to download api page", "unable to download video data",
                "winerror 10054", "winerror 10060", "winerror 10061", "winerror 11001", "forcibly closed",
                "разорвал существующее подключение", "удаленный хост", "удалённый хост", "не удалось установить соединение"))
        {
            return Make(
                ErrorCategory.Network,
                "Проблема с подключением к интернету",
                "Не удалось связаться с YouTube. Проверьте интернет и повторите попытку.");
        }

        // --- Local disk -----------------------------------------------------------------------
        if (Has(lower, "no space left", "disk full", "not enough space", "there is not enough space"))
        {
            return Make(
                ErrorCategory.Disk,
                "Недостаточно места на диске",
                "Освободите место в папке сохранения и повторите попытку.");
        }

        if (Has(lower, "permission denied", "access is denied", "access denied", "read-only file system", "errno 13", "unauthorizedaccessexception", "filename too long"))
        {
            return Make(
                ErrorCategory.Disk,
                "Нет доступа к папке сохранения",
                "Приложение не может записать файл в выбранную папку. Выберите другую папку в настройках или проверьте права доступа.");
        }

        if (exitCode != 0)
        {
            var detail = LastMeaningfulLine(text);
            var message = "Проверьте подключение к интернету и повторите попытку. Если ошибка повторяется, обновите yt-dlp в разделе «Настройки → Инструменты».";
            if (!string.IsNullOrWhiteSpace(detail))
            {
                message += " Технические подробности: " + Truncate(detail, 260);
            }

            return Make(
                ErrorCategory.Unknown,
                "Не удалось выполнить загрузку",
                message);
        }

        return new DownloadError(ErrorCategory.None, "", "");
    }

    public static DownloadError MissingTool(string toolName, string message) =>
        new(ErrorCategory.MissingTool, $"Не найден {toolName}", message);

    private static bool Has(string lowerText, params string[] needles)
    {
        foreach (var needle in needles)
        {
            if (lowerText.Contains(needle, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static string? LastMeaningfulLine(string text)
    {
        var lines = text.Replace("\r", string.Empty)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(line => !line.StartsWith("Traceback", StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (lines.Count == 0)
        {
            return null;
        }

        return lines[^1];
    }

    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength].TrimEnd() + "…";

    private static string? TechnicalTail(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var lines = text.Replace("\r", string.Empty).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var tail = new StringBuilder();
        for (var i = Math.Max(0, lines.Length - 10); i < lines.Length; i++)
        {
            if (tail.Length + lines[i].Length > 1800)
            {
                break;
            }

            tail.AppendLine(lines[i]);
        }

        return tail.ToString().Trim();
    }
}
