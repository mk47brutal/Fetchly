namespace DownloadManager.Core;

/// <summary>Finds http(s) links in pasted or copied text.</summary>
public static class LinkExtractor
{
    private static readonly char[] Wrappers = ['<', '>', '"', '\'', '(', ')', '[', ']', ',', ';'];

    /// <summary>Distinct valid http(s) links, in order of appearance, at most <paramref name="max"/>.</summary>
    public static IReadOnlyList<string> Find(string? text, int max = 200)
    {
        var result = new List<string>();
        if (string.IsNullOrWhiteSpace(text) || max <= 0) return result;

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var token in text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = token.Trim(Wrappers);
            if (!UrlValidator.TryParse(candidate, out var uri, out _)) continue;
            if (!seen.Add(uri.AbsoluteUri)) continue;

            result.Add(uri.AbsoluteUri);
            if (result.Count >= max) break;
        }
        return result;
    }
}
