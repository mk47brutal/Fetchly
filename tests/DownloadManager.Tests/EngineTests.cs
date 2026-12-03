using DownloadManager.Core;
using DownloadManager.Networking;
using static DownloadManager.Tests.TestHelpers;

namespace DownloadManager.Tests;

public class EngineTests
{
    [Fact]
    public async Task Downloads_complete_file_with_exact_bytes_and_reports_progress()
    {
        using var dir = new TempDir();
        using var server = new TestServer(2_000_000);
        using var http = DownloadHttpClientFactory.Create();
        var engine = new HttpDownloadEngine(http);
        var item = NewItem(server, dir);

        var reports = new List<DownloadProgress>();
        await engine.RunAsync(item, new InlineProgress<DownloadProgress>(p => { lock (reports) reports.Add(p); }), default);

        Assert.Equal("file.bin", item.FileName);
        Assert.Equal(server.Content, await File.ReadAllBytesAsync(item.FinalPath));
        Assert.Equal(server.Content.Length, item.DownloadedBytes);
        Assert.Equal(server.Content.Length, item.TotalBytes);
        Assert.True(item.AcceptsRanges);
        Assert.Equal("\"v1\"", item.ETag);
        Assert.NotNull(item.LastModified);
        Assert.False(File.Exists(item.TempPath));
        Assert.NotEmpty(reports);
        Assert.Equal(server.Content.Length, reports[^1].DownloadedBytes);
    }

    [Fact]
    public async Task Follows_redirects()
    {
        using var dir = new TempDir();
        using var server = new TestServer(100_000);
        using var http = DownloadHttpClientFactory.Create();
        var item = NewItem(server, dir, "redirect");

        await new HttpDownloadEngine(http).RunAsync(item, NoProgress, default);

        Assert.Equal("file.bin", item.FileName);
        Assert.Equal(server.Content, await File.ReadAllBytesAsync(item.FinalPath));
    }

    [Theory]
    [InlineData("attachment; filename=\"my file.bin\"", "my file.bin")]
    [InlineData("attachment; filename*=UTF-8''r%C3%A9sum%C3%A9.bin", "résumé.bin")]
    public async Task Uses_content_disposition_file_name(string header, string expected)
    {
        using var dir = new TempDir();
        using var server = new TestServer(50_000) { ContentDisposition = header };
        using var http = DownloadHttpClientFactory.Create();
        var item = NewItem(server, dir);

        await new HttpDownloadEngine(http).RunAsync(item, NoProgress, default);

        Assert.Equal(expected, item.FileName);
        Assert.True(File.Exists(item.FinalPath));
    }

    [Fact]
    public async Task User_chosen_file_name_is_never_overridden()
    {
        using var dir = new TempDir();
        using var server = new TestServer(50_000) { ContentDisposition = "attachment; filename=\"server.bin\"" };
        using var http = DownloadHttpClientFactory.Create();
        var item = NewItem(server, dir);
        item.FileName = "mine.bin";
        item.FileNameLocked = true;

        await new HttpDownloadEngine(http).RunAsync(item, NoProgress, default);

        Assert.Equal("mine.bin", item.FileName);
    }

    [Fact]
    public async Task Never_overwrites_existing_files()
    {
        using var dir = new TempDir();
        using var server = new TestServer(10_000);
        using var http = DownloadHttpClientFactory.Create();
        var engine = new HttpDownloadEngine(http);

        var first = NewItem(server, dir);
        await engine.RunAsync(first, NoProgress, default);
        var second = NewItem(server, dir);
        await engine.RunAsync(second, NoProgress, default);

        Assert.Equal("file.bin", first.FileName);
        Assert.Equal("file (1).bin", second.FileName);
        Assert.True(File.Exists(first.FinalPath));
        Assert.True(File.Exists(second.FinalPath));
    }

    [Fact]
    public async Task Resumes_with_range_request_after_interruption()
    {
        using var dir = new TempDir();
        using var server = new TestServer(2_000_000) { FailAfterBytes = 600_000 };
        using var http = DownloadHttpClientFactory.Create();
        var engine = new HttpDownloadEngine(http);
        var item = NewItem(server, dir);

        await Assert.ThrowsAnyAsync<Exception>(() => engine.RunAsync(item, NoProgress, default));

        Assert.True(File.Exists(item.TempPath));
        var partial = new FileInfo(item.TempPath).Length;
        Assert.True(partial < server.Content.Length);
        server.RangeRequests.Clear();

        await engine.RunAsync(item, NoProgress, default);

        Assert.Equal(server.Content, await File.ReadAllBytesAsync(item.FinalPath));
        if (partial > 0)
            Assert.Contains($"bytes={partial}-", server.RangeRequests);
    }

    [Fact]
    public async Task Restarts_from_zero_when_the_remote_file_changed()
    {
        using var dir = new TempDir();
        using var server = new TestServer(2_000_000) { FailAfterBytes = 500_000 };
        using var http = DownloadHttpClientFactory.Create();
        var engine = new HttpDownloadEngine(http);
        var item = NewItem(server, dir);

        await Assert.ThrowsAnyAsync<Exception>(() => engine.RunAsync(item, NoProgress, default));

        var changed = TestServer.MakeContent(1_200_000, seed: 2);
        server.Content = changed;
        server.ETag = "\"v2\"";

        await engine.RunAsync(item, NoProgress, default);

        Assert.Equal(changed, await File.ReadAllBytesAsync(item.FinalPath));
        Assert.Equal("\"v2\"", item.ETag);
        Assert.Equal(changed.Length, item.TotalBytes);
    }

    [Fact]
    public async Task Falls_back_to_single_stream_when_ranges_are_unsupported()
    {
        using var dir = new TempDir();
        using var server = new TestServer(1_500_000) { SupportRanges = false, FailAfterBytes = 400_000 };
        using var http = DownloadHttpClientFactory.Create();
        var engine = new HttpDownloadEngine(http);
        var item = NewItem(server, dir);

        await Assert.ThrowsAnyAsync<Exception>(() => engine.RunAsync(item, NoProgress, default));
        Assert.False(item.AcceptsRanges);

        await engine.RunAsync(item, NoProgress, default);

        Assert.Empty(server.RangeRequests);
        Assert.Equal(server.Content, await File.ReadAllBytesAsync(item.FinalPath));
    }

    [Fact]
    public async Task Reports_http_errors()
    {
        using var dir = new TempDir();
        using var server = new TestServer(10);
        using var http = DownloadHttpClientFactory.Create();
        var item = NewItem(server, dir, "missing");

        var ex = await Assert.ThrowsAsync<DownloadException>(
            () => new HttpDownloadEngine(http).RunAsync(item, NoProgress, default));

        Assert.Equal(System.Net.HttpStatusCode.NotFound, ex.StatusCode);
    }

    [Fact]
    public async Task Rejects_unsupported_schemes()
    {
        using var dir = new TempDir();
        using var http = DownloadHttpClientFactory.Create();
        var item = new DownloadItem
        {
            Url = "ftp://example.com/a.zip",
            DestinationDirectory = Path.Combine(dir.Root, "out"),
            TempPath = Path.Combine(dir.Root, "tmp", "a.part"),
        };

        await Assert.ThrowsAsync<DownloadException>(
            () => new HttpDownloadEngine(http).RunAsync(item, NoProgress, default));
    }

    [Fact]
    public async Task Cancellation_stops_the_transfer()
    {
        using var dir = new TempDir();
        using var server = new TestServer(4_000_000) { ChunkDelayMs = 5 };
        using var http = DownloadHttpClientFactory.Create();
        var item = NewItem(server, dir);
        using var cts = new CancellationTokenSource(300);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => new HttpDownloadEngine(http).RunAsync(item, NoProgress, cts.Token));

        Assert.False(File.Exists(item.FinalPath));
    }

    [Fact]
    public async Task Sends_the_referrer_header()
    {
        using var dir = new TempDir();
        using var server = new TestServer(50_000);
        using var http = DownloadHttpClientFactory.Create();
        var item = NewItem(server, dir);
        item.Referrer = "https://site.example/page";

        await new HttpDownloadEngine(http).RunAsync(item, NoProgress, default);

        Assert.All(server.Referers, r => Assert.Equal("https://site.example/page", r));
        Assert.NotEmpty(server.Referers);
    }

    [Fact]
    public async Task Reuses_browser_cookie_and_user_agent_context()
    {
        using var dir = new TempDir();
        using var server = new TestServer(100_000);
        using var http = DownloadHttpClientFactory.Create();
        var item = NewItem(server, dir);
        item.BrowserCookieHeader = "session=test-cookie; gate=1";
        item.BrowserUserAgent = "TestBrowser/1.0";

        await new HttpDownloadEngine(http).RunAsync(item, NoProgress, default);

        Assert.NotEmpty(server.Cookies);
        Assert.All(server.Cookies, c => Assert.Equal("session=test-cookie; gate=1", c));
        Assert.NotEmpty(server.UserAgents);
        Assert.All(server.UserAgents, ua => Assert.Equal("TestBrowser/1.0", ua));
    }

    [Fact]
    public async Task Refuses_to_save_a_web_page_as_a_file()
    {
        using var dir = new TempDir();
        using var server = new TestServer(3_000) { ContentType = "text/html; charset=utf-8", SupportRanges = false };
        using var http = DownloadHttpClientFactory.Create();
        var item = NewItem(server, dir);

        var ex = await Assert.ThrowsAsync<DownloadException>(() =>
            new HttpDownloadEngine(http).RunAsync(item, NoProgress, default));

        Assert.Contains("web page", ex.Message);
        Assert.False(File.Exists(item.FinalPath));
    }
}
