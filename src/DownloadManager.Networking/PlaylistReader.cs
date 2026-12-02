using System.Diagnostics;
using System.Globalization;
using DownloadManager.Core;

namespace DownloadManager.Networking;

/// <summary>Lists the video ids in a YouTube playlist with yt-dlp (titles are read later, per video).</summary>
public sealed class PlaylistReader
{
    private readonly ToolManager _tools;

    public PlaylistReader(ToolManager tools) => _tools = tools ?? throw new ArgumentNullException(nameof(tools));

    public async Task<IReadOnlyList<string>> GetVideoIdsAsync(string playlistId, int max, IProgress<string>? status, CancellationToken ct)
    {
        if (!_tools.AreInstalled)
            await _tools.EnsureInstalledAsync(status, ct).ConfigureAwait(false);

        status?.Report("Reading playlist...");
        string[] args =
        [
            "--ignore-config", "--no-warnings", "--flat-playlist", "--print", "id",
            "--playlist-end", Math.Max(1, max).ToString(CultureInfo.InvariantCulture),
            "--cache-dir", _tools.CacheDirectory,
            VideoSites.PlaylistUrl(playlistId),
        ];

        using var process = new Process { StartInfo = _tools.CreateStartInfo(_tools.YtDlpPath, args, _tools.ToolsDirectory) };
        try { process.Start(); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            throw new DownloadException("Could not start yt-dlp: " + ex.Message, null, ex);
        }

        var errorTask = process.StandardError.ReadToEndAsync(ct);
        var ids = new List<string>();
        try
        {
            string? line;
            while ((line = await process.StandardOutput.ReadLineAsync(ct).ConfigureAwait(false)) is not null)
            {
                line = line.Trim();
                if (VideoSites.IsValidVideoId(line) && !ids.Contains(line)) ids.Add(line);
            }
            await process.WaitForExitAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            if (!process.HasExited)
            {
                try { process.Kill(entireProcessTree: true); }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            }
        }

        var error = await errorTask.ConfigureAwait(false);
        if (process.ExitCode != 0 && ids.Count == 0)
            throw new DownloadException(YtDlpEngine.FriendlyError(error));
        return ids;
    }
}
