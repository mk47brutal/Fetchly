using System.Net;
using System.Net.Http;

namespace DownloadManager.Core.Net;

/// <summary>Builds requests that look like the browser's own (cookies, referer, user-agent).</summary>
public static class BrowserRequest
{
    public const string DefaultUserAgent =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/130.0.0.0 Safari/537.36 Edg/130.0.0.0";

    public static HttpClientHandler CreateHandler() => new()
    {
        AllowAutoRedirect = true,
        MaxAutomaticRedirections = 20,
        UseCookies = false,                                  // we send the browser's Cookie header ourselves
        AutomaticDecompression = DecompressionMethods.None   // keep byte ranges exact
    };

    public static HttpRequestMessage Create(HttpMethod method, DownloadRequestContext ctx)
    {
        var req = new HttpRequestMessage(method, ctx.EffectiveUrl);
        Apply(req, ctx);
        return req;
    }

    public static void Apply(HttpRequestMessage req, DownloadRequestContext ctx)
    {
        req.Headers.UserAgent.ParseAdd(string.IsNullOrWhiteSpace(ctx.UserAgent) ? DefaultUserAgent : ctx.UserAgent);
        req.Headers.TryAddWithoutValidation("Accept", "*/*");
        req.Headers.TryAddWithoutValidation("Accept-Language", "en-US,en;q=0.9");

        if (Uri.TryCreate(ctx.Referrer, UriKind.Absolute, out var referrer))
            req.Headers.Referrer = referrer;

        if (!string.IsNullOrWhiteSpace(ctx.CookieHeader))
            req.Headers.TryAddWithoutValidation("Cookie", ctx.CookieHeader);
    }
}
