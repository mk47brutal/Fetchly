namespace DownloadManager.Core;

/// <summary>Recognises video-page links (currently YouTube) that need the media engine instead of a plain HTTP download.</summary>
public static class VideoSites
{
    /// <summary>True for a watch / shorts / live / embed link or a youtu.be link that carries a valid 11-character video id.</summary>
    public static bool TryGetVideoId(Uri? uri, out string id)
    {
        id = "";
        if (uri is null || !uri.IsAbsoluteUri || uri.Scheme is not ("http" or "https")) return false;

        var host = uri.Host.ToLowerInvariant();
        var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        string? candidate = null;

        if (host == "youtu.be")
        {
            candidate = segments.Length >= 1 ? segments[0] : null;
        }
        else if (host == "youtube.com" || host.EndsWith(".youtube.com", StringComparison.Ordinal))
        {
            if (segments.Length == 1 && segments[0] == "watch")
                candidate = QueryValue(uri.Query, "v");
            else if (segments.Length == 2 && segments[0] is "shorts" or "live" or "embed" or "v")
                candidate = segments[1];
        }

        if (!IsValidId(candidate)) return false;
        id = candidate!;
        return true;
    }

    public static bool IsVideoPage(Uri? uri) => TryGetVideoId(uri, out _);

    /// <summary>The list id of any YouTube link that carries one (a playlist page, or a watch link opened from a playlist).</summary>
    public static bool TryGetPlaylistId(Uri? uri, out string id)
    {
        id = "";
        if (uri is null || !uri.IsAbsoluteUri || uri.Scheme is not ("http" or "https")) return false;

        var host = uri.Host.ToLowerInvariant();
        if (host != "youtube.com" && !host.EndsWith(".youtube.com", StringComparison.Ordinal)) return false;

        var list = QueryValue(uri.Query, "list");
        if (list is not { Length: >= 10 and <= 64 } || !list.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            return false;
        id = list;
        return true;
    }

    /// <summary>True for a link that points at a playlist page and not at one video.</summary>
    public static bool IsPlaylistOnly(Uri? uri) =>
        uri is not null && TryGetPlaylistId(uri, out _) && !TryGetVideoId(uri, out _) &&
        uri.AbsolutePath.TrimEnd('/') == "/playlist";

    public static string PlaylistUrl(string id) => "https://www.youtube.com/playlist?list=" + id;

    public static bool IsValidVideoId(string? id) => IsValidId(id);

    public static bool IsVideoPage(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && IsVideoPage(uri);

    /// <summary>The clean link for a video id: no playlist, time or tracking parameters.</summary>
    public static string CanonicalUrl(string id) => "https://www.youtube.com/watch?v=" + id;

    private static bool IsValidId(string? s) =>
        s is { Length: 11 } && s.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    private static string? QueryValue(string query, string key)
    {
        foreach (var pair in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = pair.IndexOf('=');
            if (eq <= 0) continue;
            if (string.Equals(pair[..eq], key, StringComparison.Ordinal))
                return Uri.UnescapeDataString(pair[(eq + 1)..]);
        }
        return null;
    }
}
