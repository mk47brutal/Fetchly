using System.ComponentModel;
using DownloadManager.Core;

namespace DownloadManager.UI;

/// <summary>Display wrapper around a DownloadItem; Refresh() re-reads every property.</summary>
public sealed class DownloadRow : INotifyPropertyChanged
{
    public DownloadRow(DownloadItem item) => Item = item;

    public DownloadItem Item { get; }
    public event PropertyChangedEventHandler? PropertyChanged;

    public void Refresh() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));

    public string FileName => Item.FileName;

    public string Category => FileCategories.ForFileName(Item.FileName);

    public string Queue => Item.QueueName;

    /// <summary>Segoe Fluent / MDL2 icon for the file type.</summary>
    public string Glyph => Category switch
    {
        FileCategories.Video => "\uE714",
        FileCategories.Music => "\uE8D6",
        FileCategories.Images => "\uE91B",
        FileCategories.Archives => "\uE7B8",
        _ => "\uE8A5",
    };

    /// <summary>Where the file comes from (the link's host), shown under the name.</summary>
    public string Host => Uri.TryCreate(Item.Url, UriKind.Absolute, out var uri)
        ? uri.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? uri.Host[4..] : uri.Host
        : "";

    public string Status => Item.Status == DownloadStatus.Downloading && Item.StatusNote is { Length: > 0 } note
        ? note
        : StatusText;

    /// <summary>Coarse state used by the list to colour the status text.</summary>
    public string StatusKind => Item.Status switch
    {
        DownloadStatus.Completed => "completed",
        DownloadStatus.Downloading => "downloading",
        DownloadStatus.Failed => "failed",
        DownloadStatus.Paused => "paused",
        _ => "other",
    };

    private string StatusText => Item.Status switch
    {
        DownloadStatus.Queued => "Queued",
        DownloadStatus.Downloading => "Downloading",
        DownloadStatus.Paused => "Paused",
        DownloadStatus.Completed => "Completed",
        DownloadStatus.Cancelled => "Cancelled",
        DownloadStatus.Failed => string.IsNullOrEmpty(Item.ErrorMessage) ? "Failed" : "Failed: " + Item.ErrorMessage,
        _ => Item.Status.ToString(),
    };

    public string Size => Item.TotalBytes >= 0 ? FormatBytes(Item.TotalBytes) : "Unknown";
    public string Downloaded => FormatBytes(Item.DownloadedBytes);

    public double Percent => Item.Status == DownloadStatus.Completed ? 100 : Item.Percent ?? 0;
    public string PercentText => Item.Status == DownloadStatus.Completed ? "100%"
        : Item.Percent is double p ? $"{p:0.0}%" : "";
    public bool IsIndeterminate => Item.Status == DownloadStatus.Downloading && Item.TotalBytes < 0;

    public string Speed => Item.Status == DownloadStatus.Downloading && Item.BytesPerSecond >= 1
        ? FormatBytes((long)Item.BytesPerSecond) + "/s" : "";

    public string Remaining => Item.Status == DownloadStatus.Downloading && Item.Remaining is TimeSpan t
        ? FormatTime(t) : "";

    public static string FormatBytes(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double value = Math.Max(0, bytes);
        var i = 0;
        while (value >= 1024 && i < units.Length - 1) { value /= 1024; i++; }
        return i == 0 ? $"{value:0} {units[i]}" : $"{value:0.##} {units[i]}";
    }

    private static string FormatTime(TimeSpan t) =>
        t.TotalHours >= 1 ? $"{(int)t.TotalHours}h {t.Minutes}m"
        : t.TotalMinutes >= 1 ? $"{t.Minutes}m {t.Seconds}s"
        : $"{t.Seconds}s";
}
