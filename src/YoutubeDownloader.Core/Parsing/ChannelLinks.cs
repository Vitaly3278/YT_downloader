namespace YoutubeDownloader.Core.Parsing;

/// <summary>Builds channel-tab URLs for yt-dlp. A plain channel link means "all videos" (the Videos tab).</summary>
public static class ChannelLinks
{
    private static readonly string[] TabSuffixes =
    {
        "/videos", "/shorts", "/streams", "/featured", "/playlists", "/community",
        "/about", "/podcasts", "/releases", "/courses",
    };

    /// <summary>
    /// Base channel URLs become /videos. Explicit /shorts and /streams tabs are kept, so those can be fetched
    /// separately; any other known tab suffix is removed before /videos is appended.
    /// </summary>
    public static string GetVideosUrl(string channelUrl)
    {
        if (!Uri.TryCreate(channelUrl, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return channelUrl;
        }

        var path = uri.AbsolutePath.TrimEnd('/');
        if (path.EndsWith("/videos", StringComparison.OrdinalIgnoreCase) ||
            path.EndsWith("/shorts", StringComparison.OrdinalIgnoreCase) ||
            path.EndsWith("/streams", StringComparison.OrdinalIgnoreCase))
        {
            return "https://www.youtube.com" + path;
        }

        foreach (var suffix in TabSuffixes.OrderByDescending(s => s.Length))
        {
            if (path.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                path = path[..^suffix.Length];
                break;
            }
        }

        return "https://www.youtube.com" + path + "/videos";
    }
}
