using YoutubeDownloader.Core.Models;

namespace YoutubeDownloader.Core.Errors;

/// <summary>Errors worth retrying automatically; permanent errors (private/unavailable, disk, missing tools) are not.</summary>
public static class RetryPolicy
{
    public static bool IsAutoRetryable(ErrorCategory category) =>
        category is ErrorCategory.Network or ErrorCategory.AuthenticationRequired or ErrorCategory.Unknown;
}
