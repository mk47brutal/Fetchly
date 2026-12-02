namespace DownloadManager.Core;

public static class UrlValidator
{
    public const int MaxLength = 8192;

    public static bool TryParse(string? input, out Uri uri, out string error)
    {
        uri = null!;
        error = "";

        if (string.IsNullOrWhiteSpace(input)) { error = "URL is empty."; return false; }
        var text = input.Trim();
        if (text.Length > MaxLength) { error = "URL is too long."; return false; }
        if (!Uri.TryCreate(text, UriKind.Absolute, out var parsed)) { error = "URL is not valid."; return false; }
        if (parsed.Scheme != Uri.UriSchemeHttp && parsed.Scheme != Uri.UriSchemeHttps)
        {
            error = $"Unsupported scheme '{parsed.Scheme}'. Only http and https are allowed.";
            return false;
        }
        if (string.IsNullOrEmpty(parsed.Host)) { error = "URL has no host."; return false; }

        uri = parsed;
        return true;
    }

    /// <summary>Log-safe form of a URL: no query string, fragment, credentials or path.</summary>
    public static string Redact(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) ? $"{u.Scheme}://{u.Host}/..." : "(invalid url)";
}
