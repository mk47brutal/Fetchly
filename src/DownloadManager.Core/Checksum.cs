using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace DownloadManager.Core;

public static class Checksum
{
    private static readonly Regex Sha256 = new("(?<![0-9a-fA-F])[0-9a-fA-F]{64}(?![0-9a-fA-F])", RegexOptions.Compiled);

    /// <summary>Lower-case hex SHA-256 of a file, read in streaming fashion (safe for multi-GB files).</summary>
    public static async Task<string> ComputeSha256Async(string path, CancellationToken ct = default)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, FileOptions.Asynchronous | FileOptions.SequentialScan);
        var hash = await SHA256.HashDataAsync(stream, ct).ConfigureAwait(false);
        return Convert.ToHexStringLower(hash);
    }

    /// <summary>
    /// Finds a SHA-256 in free text (a bare hash, "hash  file.iso" or "SHA256: hash"). Returns lower-case hex, or null
    /// when there is none or when the text contains more than one different hash (ambiguous).
    /// </summary>
    public static string? ExtractSha256(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var found = Sha256.Matches(text).Select(m => m.Value.ToLowerInvariant()).Distinct().ToList();
        return found.Count == 1 ? found[0] : null;
    }
}
