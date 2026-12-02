namespace DownloadManager.Core;

/// <summary>The video / audio choices offered for YouTube downloads. The ids are part of the browser protocol.</summary>
public static class MediaFormats
{
    public const string Best = "best";

    public sealed record Option(string Id, string Label, bool AudioOnly, string Extension);

    public static readonly IReadOnlyList<Option> All =
    [
        new("best", "Best quality (video + audio)", false, "mp4"),
        new("1080", "1080p video", false, "mp4"),
        new("720", "720p video", false, "mp4"),
        new("480", "480p video", false, "mp4"),
        new("audio-mp3", "Audio only (MP3)", true, "mp3"),
        new("audio-m4a", "Audio only (M4A, original quality)", true, "m4a"),
    ];

    public static Option? Find(string? id) =>
        id is null ? null : All.FirstOrDefault(o => string.Equals(o.Id, id, StringComparison.Ordinal));

    public static bool IsValid(string? id) => Find(id) is not null;
}
