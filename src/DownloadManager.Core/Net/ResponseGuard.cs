using System.Net;
using System.Net.Http;

namespace DownloadManager.Core.Net;

public sealed class UnexpectedHtmlException : IOException
{
    public UnexpectedHtmlException(string message) : base(message) { }
}

public static class ResponseGuard
{
    /// <summary>
    /// Call right after headers arrive (ResponseHeadersRead), before writing any bytes.
    /// Throws if the server sent a web page where a file was expected.
    /// </summary>
    public static void EnsureNotHtmlPage(HttpResponseMessage resp, DownloadRequestContext ctx, string? targetFileName = null)
    {
        var type = resp.Content.Headers.ContentType?.MediaType;
        if (!IsHtml(type)) return;

        // Explicit attachment => the server really means to send a file.
        if (string.Equals(resp.Content.Headers.ContentDisposition?.DispositionType, "attachment",
                StringComparison.OrdinalIgnoreCase)) return;

        // The browser itself said this download is HTML.
        if (IsHtml(ctx.Mime)) return;

        // The user/file name really is an html file.
        var ext = Path.GetExtension(targetFileName ?? GetFileName(resp) ?? "");
        if (ext.Equals(".html", StringComparison.OrdinalIgnoreCase) ||
            ext.Equals(".htm", StringComparison.OrdinalIgnoreCase)) return;

        throw new UnexpectedHtmlException(
            $"The server returned a web page (HTTP {(int)resp.StatusCode}) instead of the file. " +
            "The link probably needs a login/cookies, a referer, or is a landing page, not a direct file link.");
    }

    /// <summary>For segments after the first: a 200 instead of 206 means the server ignored Range.</summary>
    public static bool RangeHonored(HttpResponseMessage resp) => resp.StatusCode == HttpStatusCode.PartialContent;

    public static string? GetFileName(HttpResponseMessage resp)
    {
        var cd = resp.Content.Headers.ContentDisposition;
        var name = cd?.FileNameStar ?? cd?.FileName;
        return string.IsNullOrWhiteSpace(name) ? null : name.Trim('"');
    }

    private static bool IsHtml(string? type) =>
        type != null && (type.Equals("text/html", StringComparison.OrdinalIgnoreCase) ||
                         type.Equals("application/xhtml+xml", StringComparison.OrdinalIgnoreCase));
}
