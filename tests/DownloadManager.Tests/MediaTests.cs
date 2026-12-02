using System.Text.Json;
using DownloadManager.Core;
using DownloadManager.Core.Ipc;
using DownloadManager.Networking;
using DownloadManager.Storage;

namespace DownloadManager.Tests;

public class VideoSitesTests
{
    private const string Id = "dQw4w9WgXcQ";

    [Theory]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ")]
    [InlineData("https://youtube.com/watch?v=dQw4w9WgXcQ&list=PL123&t=42s")]
    [InlineData("https://m.youtube.com/watch?v=dQw4w9WgXcQ")]
    [InlineData("https://music.youtube.com/watch?v=dQw4w9WgXcQ")]
    [InlineData("https://youtu.be/dQw4w9WgXcQ?si=abc")]
    [InlineData("https://www.youtube.com/shorts/dQw4w9WgXcQ")]
    [InlineData("https://www.youtube.com/embed/dQw4w9WgXcQ")]
    public void Recognises_video_links(string url)
    {
        Assert.True(VideoSites.TryGetVideoId(new Uri(url), out var id));
        Assert.Equal(Id, id);
    }

    [Theory]
    [InlineData("https://www.youtube.com/")]
    [InlineData("https://www.youtube.com/playlist?list=PL123")]
    [InlineData("https://www.youtube.com/watch")]
    [InlineData("https://www.youtube.com/watch?v=short")]
    [InlineData("https://notyoutube.com/watch?v=dQw4w9WgXcQ")]
    [InlineData("https://youtube.com.evil.example/watch?v=dQw4w9WgXcQ")]
    [InlineData("https://example.com/video.mp4")]
    public void Rejects_everything_else(string url) =>
        Assert.False(VideoSites.IsVideoPage(url));

    [Fact]
    public void Canonical_url_keeps_only_the_id() =>
        Assert.Equal("https://www.youtube.com/watch?v=" + Id, VideoSites.CanonicalUrl(Id));

    [Fact]
    public void Format_ids_are_validated()
    {
        Assert.True(MediaFormats.IsValid("best"));
        Assert.True(MediaFormats.IsValid("audio-mp3"));
        Assert.False(MediaFormats.IsValid("4k"));
        Assert.False(MediaFormats.IsValid(null));
    }
}

public class MediaIpcTests
{
    private static JsonElement Payload(object o) => JsonDocument.Parse(JsonSerializer.Serialize(o)).RootElement.Clone();

    [Fact]
    public void Media_is_accepted_for_youtube_links()
    {
        var ok = IpcParser.TryGetAddDownload(
            Payload(new { url = "https://youtu.be/dQw4w9WgXcQ", media = "720", source = "popup-youtube" }), out var add, out _);
        Assert.True(ok);
        Assert.Equal("720", add!.Media);
    }

    [Fact]
    public void Media_is_optional()
    {
        Assert.True(IpcParser.TryGetAddDownload(Payload(new { url = "https://example.com/a.zip" }), out var add, out _));
        Assert.Null(add!.Media);
    }

    [Fact]
    public void Unknown_media_formats_are_rejected()
    {
        Assert.False(IpcParser.TryGetAddDownload(
            Payload(new { url = "https://youtu.be/dQw4w9WgXcQ", media = "--exec calc" }), out _, out var error));
        Assert.Equal("invalid_media", error!.Code);
    }

    [Fact]
    public void Media_is_rejected_for_other_sites()
    {
        Assert.False(IpcParser.TryGetAddDownload(
            Payload(new { url = "https://example.com/a.zip", media = "best" }), out _, out var error));
        Assert.Equal("media_not_supported", error!.Code);
    }
}

public class MediaManagerTests
{
    private sealed class NoopEngine : IDownloadEngine
    {
        public Task RunAsync(DownloadItem item, IProgress<DownloadProgress> progress, CancellationToken ct) =>
            Task.CompletedTask;
    }

    [Fact]
    public async Task Youtube_links_become_media_downloads_with_a_clean_url()
    {
        using var dir = new TempDir();
        var repo = new SqliteDownloadRepository(Path.Combine(dir.Root, "x.sqlite"));
        await repo.InitializeAsync();
        var options = new DownloadManagerOptions
        {
            DefaultDirectory = Path.Combine(dir.Root, "dl"),
            TempDirectory = Path.Combine(dir.Root, "tmp"),
        };
        await using var manager = new DownloadManagerService(repo, new NoopEngine(), options);
        await manager.InitializeAsync();

        var item = await manager.AddAsync("https://www.youtube.com/watch?v=dQw4w9WgXcQ&list=PL1&t=9s",
            mediaFormat: "audio-mp3", startNow: false);

        Assert.Equal("audio-mp3", item.MediaFormat);
        Assert.Equal("https://www.youtube.com/watch?v=dQw4w9WgXcQ", item.Url);
        Assert.False(item.FileNameLocked);
        Assert.EndsWith(".mp3", item.FileName);

        var stored = await repo.GetAsync(item.Id);
        Assert.Equal("audio-mp3", stored!.MediaFormat);
    }

    [Fact]
    public async Task Plain_links_have_no_media_format_and_reject_one()
    {
        using var dir = new TempDir();
        var repo = new SqliteDownloadRepository(Path.Combine(dir.Root, "x.sqlite"));
        await repo.InitializeAsync();
        var options = new DownloadManagerOptions
        {
            DefaultDirectory = Path.Combine(dir.Root, "dl"),
            TempDirectory = Path.Combine(dir.Root, "tmp"),
        };
        await using var manager = new DownloadManagerService(repo, new NoopEngine(), options);
        await manager.InitializeAsync();

        var item = await manager.AddAsync("https://example.com/a.zip", startNow: false);
        Assert.Null(item.MediaFormat);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            manager.AddAsync("https://example.com/b.zip", mediaFormat: "best", startNow: false));
    }
}

public class YtDlpHelperTests
{
    [Theory]
    [InlineData("best")]
    [InlineData("1080")]
    [InlineData("720")]
    [InlineData("480")]
    [InlineData("audio-mp3")]
    [InlineData("audio-m4a")]
    public void Every_format_has_a_format_selector(string id)
    {
        var args = YtDlpEngine.BuildFormatArguments(id);
        Assert.Contains("-f", args);
    }

    [Fact]
    public void Height_limits_and_audio_extraction_are_applied()
    {
        Assert.Contains("bv*[height<=720]+ba/b[height<=720]/b", YtDlpEngine.BuildFormatArguments("720"));
        var mp3 = YtDlpEngine.BuildFormatArguments("audio-mp3");
        Assert.Contains("-x", mp3);
        Assert.Contains("mp3", mp3);
    }

    [Fact]
    public void Parses_progress_lines()
    {
        Assert.True(YtDlpEngine.TryParseProgress("[fetchly] 1048576 5242880 NA 262144.5", out var done, out var total, out var speed));
        Assert.Equal(1048576, done);
        Assert.Equal(5242880, total);
        Assert.Equal(262144.5, speed, 1);
    }

    [Fact]
    public void Progress_falls_back_to_the_estimate_and_tolerates_missing_speed()
    {
        Assert.True(YtDlpEngine.TryParseProgress("[fetchly] 100 NA 400 NA", out var done, out var total, out var speed));
        Assert.Equal(100, done);
        Assert.Equal(400, total);
        Assert.Equal(0, speed);
    }

    [Theory]
    [InlineData("[download] Destination: x.mp4")]
    [InlineData("[fetchly] NA NA NA NA")]
    [InlineData("")]
    public void Ignores_other_lines(string line) =>
        Assert.False(YtDlpEngine.TryParseProgress(line, out _, out _, out _));

    [Theory]
    [InlineData("ERROR: [youtube] abc: Private video. Sign in if you've been granted access", "This video is private.")]
    [InlineData("ERROR: [youtube] abc: Video unavailable", "This video is unavailable.")]
    [InlineData("ERROR: [youtube] abc: Requested format is not available. Use --list-formats", "That quality is not available for this video. Try Best quality.")]
    public void Friendly_errors(string stderr, string expected) =>
        Assert.Equal(expected, YtDlpEngine.FriendlyError(stderr));

    [Fact]
    public void Unknown_errors_keep_the_useful_part()
    {
        var text = YtDlpEngine.FriendlyError("WARNING: x\nERROR: [youtube] abc123: Something odd happened\n");
        Assert.Equal("Something odd happened", text);
    }

    [Fact]
    public void Extraction_failures_trigger_an_update_but_unavailable_videos_do_not()
    {
        Assert.True(YtDlpEngine.NeedsNewerYtDlp("Unable to extract player response"));
        Assert.True(YtDlpEngine.NeedsNewerYtDlp("HTTP Error 403: Forbidden"));
        Assert.False(YtDlpEngine.NeedsNewerYtDlp("This video is private."));
    }
}

public class ToolChecksumTests
{
    private const string A = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string B = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";

    [Fact]
    public void Finds_the_hash_for_the_named_file_in_a_list()
    {
        var text = $"{A}  yt-dlp\n{B} *yt-dlp.exe\n";
        Assert.Equal(B, ToolManager.FindSha256(text, "yt-dlp.exe"));
        Assert.Equal(A, ToolManager.FindSha256(text, "yt-dlp"));
    }

    [Fact]
    public void Accepts_paths_and_a_single_bare_hash()
    {
        Assert.Equal(A, ToolManager.FindSha256($"{A}  ./builds/ffmpeg.zip\r\n", "ffmpeg.zip"));
        Assert.Equal(B, ToolManager.FindSha256(B.ToUpperInvariant() + "\n", "anything.zip"));
    }

    [Fact]
    public void Returns_null_when_the_file_is_not_listed()
    {
        Assert.Null(ToolManager.FindSha256($"{A}  other.exe\n{B}  more.exe\n", "yt-dlp.exe"));
        Assert.Null(ToolManager.FindSha256("", "yt-dlp.exe"));
        Assert.Null(ToolManager.FindSha256("not a checksum file", "yt-dlp.exe"));
    }
}

public class LinkExtractorTests
{
    [Fact]
    public void Finds_distinct_http_links_in_messy_text()
    {
        var links = LinkExtractor.Find("see <https://example.com/a.zip>, and (https://example.com/b.iso);\nhttps://example.com/a.zip ftp://x/y not-a-link");
        Assert.Equal(2, links.Count);
        Assert.Equal("https://example.com/a.zip", links[0]);
        Assert.Equal("https://example.com/b.iso", links[1]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("just words and no links")]
    public void Returns_nothing_for_text_without_links(string? text) =>
        Assert.Empty(LinkExtractor.Find(text));

    [Fact]
    public void Honours_the_maximum()
    {
        var text = string.Join(' ', Enumerable.Range(1, 10).Select(i => $"https://example.com/{i}"));
        Assert.Equal(3, LinkExtractor.Find(text, 3).Count);
    }
}

public class PlaylistLinkTests
{
    [Fact]
    public void Recognises_playlist_pages_and_playlist_parameters()
    {
        var page = new Uri("https://www.youtube.com/playlist?list=PLabcdefghijk123");
        Assert.True(VideoSites.TryGetPlaylistId(page, out var id));
        Assert.Equal("PLabcdefghijk123", id);
        Assert.True(VideoSites.IsPlaylistOnly(page));
        Assert.False(VideoSites.IsVideoPage(page));

        var watch = new Uri("https://www.youtube.com/watch?v=dQw4w9WgXcQ&list=PLabcdefghijk123");
        Assert.True(VideoSites.IsVideoPage(watch));
        Assert.True(VideoSites.TryGetPlaylistId(watch, out _));
        Assert.False(VideoSites.IsPlaylistOnly(watch));
    }

    [Theory]
    [InlineData("https://example.com/playlist?list=PLabcdefghijk123")]
    [InlineData("https://www.youtube.com/playlist?list=short")]
    [InlineData("https://www.youtube.com/playlist")]
    public void Rejects_other_links(string url) =>
        Assert.False(VideoSites.TryGetPlaylistId(new Uri(url), out _));
}

public class YtDlpExtrasTests
{
    [Fact]
    public void Embed_options_add_cover_art_and_chapters_only_where_they_apply()
    {
        var video = YtDlpEngine.BuildEmbedArguments(false);
        var audio = YtDlpEngine.BuildEmbedArguments(true);
        Assert.Contains("--embed-chapters", video);
        Assert.DoesNotContain("--embed-chapters", audio);
        Assert.Contains("--embed-thumbnail", audio);
    }

    [Fact]
    public void Only_metadata_step_failures_are_forgiven()
    {
        Assert.True(YtDlpEngine.IsPostProcessingFailure("ERROR: Postprocessing: Unable to embed thumbnail"));
        Assert.False(YtDlpEngine.IsPostProcessingFailure("ERROR: [youtube] abc: Video unavailable"));
    }
}

public class AppSettingsDesignTests
{
    [Fact]
    public void Accent_and_theme_are_validated_and_the_old_modern_theme_maps_to_dark()
    {
        Assert.Equal("Terracotta", new AppSettings().Normalized().Accent);
        Assert.Equal("Forest", new AppSettings { Accent = "Forest" }.Normalized().Accent);
        Assert.Equal("Terracotta", new AppSettings { Accent = "Neon" }.Normalized().Accent);
        Assert.Equal("Dark", new AppSettings { Theme = "Modern" }.Normalized().Theme);
        Assert.Equal("System", new AppSettings { Theme = "Plaid" }.Normalized().Theme);
        Assert.True(new AppSettings().Normalized().EmbedVideoExtras);
    }
}
