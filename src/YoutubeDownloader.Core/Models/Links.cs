namespace YoutubeDownloader.Core.Models;

public sealed record LinkInfo(
    LinkKind Kind,
    string OriginalText,
    string NormalizedUrl,
    string? VideoId = null,
    string? PlaylistId = null,
    bool HasPlaylistContext = false,
    string? Error = null)
{
    public bool IsValid => Kind != LinkKind.Invalid;

    public string? PlaylistUrl => PlaylistId is null
        ? null
        : $"https://www.youtube.com/playlist?list={PlaylistId}";

    public string? VideoUrl => VideoId is null
        ? null
        : $"https://www.youtube.com/watch?v={VideoId}";
}

