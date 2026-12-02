namespace DownloadManager.Core.Net;

/// <summary>Everything the browser knew about a download that the engine needs to repeat the same request.</summary>
public sealed record DownloadRequestContext(
    string Url,
    string? FinalUrl = null,
    string? Referrer = null,
    string? UserAgent = null,
    string? CookieHeader = null,
    string? Mime = null)
{
    public string EffectiveUrl => string.IsNullOrWhiteSpace(FinalUrl) ? Url : FinalUrl!;
}
