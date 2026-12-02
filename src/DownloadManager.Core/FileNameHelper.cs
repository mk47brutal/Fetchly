using System.Text;

namespace DownloadManager.Core;

public static class FileNameHelper
{
    public const string Fallback = "download";
    private const int MaxLength = 200;
    private const string InvalidChars = "<>:\"/\\|?*";

    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    /// <summary>
    /// Turns untrusted text into a single safe file name: strips any directory part (path traversal),
    /// replaces characters Windows forbids, avoids reserved device names, trailing dots/spaces and
    /// excessive length. Unicode is preserved.
    /// </summary>
    public static string Sanitize(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return Fallback;

        name = name.Replace('\\', '/');
        var slash = name.LastIndexOf('/');
        if (slash >= 0) name = name[(slash + 1)..];

        var sb = new StringBuilder(name.Length);
        foreach (var ch in name)
            sb.Append(ch < 32 || InvalidChars.Contains(ch) ? '_' : ch);

        var cleaned = sb.ToString().Trim().TrimEnd('.', ' ');
        if (cleaned.Length == 0) return Fallback;

        var stem = cleaned.Split('.')[0];
        if (Reserved.Contains(stem)) cleaned = "_" + cleaned;

        if (cleaned.Length > MaxLength)
        {
            var ext = Path.GetExtension(cleaned);
            if (ext.Length > 20) ext = ext[..20];
            cleaned = cleaned[..(MaxLength - ext.Length)] + ext;
        }
        return cleaned;
    }

    /// <summary>Derives a file name from the last URL path segment (percent-decoded, so Unicode works).</summary>
    public static string FromUrl(Uri uri)
    {
        var segment = uri.Segments.LastOrDefault() ?? "";
        segment = Uri.UnescapeDataString(segment.TrimEnd('/'));
        return Sanitize(string.IsNullOrWhiteSpace(segment) ? uri.Host : segment);
    }
}
