using System.Diagnostics;
using DownloadManager.Core;
using DownloadManager.Networking;
using static DownloadManager.Tests.TestHelpers;

namespace DownloadManager.Tests;

public class SegmentPlanTests
{
    [Theory]
    [InlineData(10, 3)]
    [InlineData(1_000_000, 4)]
    [InlineData(1_000_003, 7)]
    [InlineData(5, 16)]      // more segments than bytes
    [InlineData(1, 1)]
    public void Plan_covers_every_byte_exactly_once(long total, int count)
    {
        var plan = SegmentPlan.Create(total, count);

        Assert.Equal(0, plan[0].Start);
        Assert.Equal(total - 1, plan[^1].End);
        Assert.Equal(total, plan.Sum(s => s.Length));
        for (var i = 1; i < plan.Count; i++)
            Assert.Equal(plan[i - 1].End + 1, plan[i].Start);          // contiguous, no overlap, no gap
        Assert.All(plan, s => Assert.True(s.Length >= 1));
    }

    [Fact]
    public void Plan_is_deterministic_so_it_can_be_rebuilt_after_a_restart() =>
        Assert.Equal(SegmentPlan.Create(123_457, 5), SegmentPlan.Create(123_457, 5));

    [Fact]
    public void Plan_rejects_nonsense()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => SegmentPlan.Create(0, 4));
        Assert.Throws<ArgumentOutOfRangeException>(() => SegmentPlan.Create(100, 0));
    }
}

public class SegmentedEngineTests
{
    private static HttpDownloadEngine Engine(HttpClient http, int connections = 4, int segmentRetries = 3, SpeedLimiter? limiter = null) =>
        new(http, new EngineOptions { MaxConnections = connections, MinSegmentBytes = 64 * 1024, SegmentRetries = segmentRetries }, limiter);

    private static string[] LeftoverTempFiles(DownloadItem item) =>
        Directory.Exists(Path.GetDirectoryName(item.TempPath)!)
            ? Directory.GetFiles(Path.GetDirectoryName(item.TempPath)!)
            : Array.Empty<string>();

    [Fact]
    public async Task Downloads_in_parallel_segments_and_merges_exact_bytes()
    {
        using var dir = new TempDir();
        using var server = new TestServer(2_000_000);
        using var http = DownloadHttpClientFactory.Create();
        var item = NewItem(server, dir);
        var reports = new List<DownloadProgress>();

        await Engine(http).RunAsync(item, new InlineProgress<DownloadProgress>(p => { lock (reports) reports.Add(p); }), default);

        Assert.Equal(server.Content, await File.ReadAllBytesAsync(item.FinalPath));
        Assert.Equal(4, item.SegmentCount);
        Assert.Equal(server.Content.Length, item.DownloadedBytes);
        Assert.Equal(server.Content.Length, item.TotalBytes);

        // exact, contiguous boundaries were requested
        Assert.Contains("bytes=0-499999", server.RangeRequests);
        Assert.Contains("bytes=500000-999999", server.RangeRequests);
        Assert.Contains("bytes=1000000-1499999", server.RangeRequests);
        Assert.Contains("bytes=1500000-1999999", server.RangeRequests);

        Assert.Empty(LeftoverTempFiles(item));                            // segment + merge files cleaned up
        Assert.Equal(server.Content.Length, reports[^1].DownloadedBytes);
    }

    [Fact]
    public async Task Falls_back_to_a_single_stream_when_the_server_has_no_range_support()
    {
        using var dir = new TempDir();
        using var server = new TestServer(1_500_000) { SupportRanges = false };
        using var http = DownloadHttpClientFactory.Create();
        var item = NewItem(server, dir);

        await Engine(http).RunAsync(item, NoProgress, default);

        Assert.Equal(server.Content, await File.ReadAllBytesAsync(item.FinalPath));
        Assert.Equal(0, item.SegmentCount);
    }

    [Fact]
    public async Task Small_files_are_not_split()
    {
        using var dir = new TempDir();
        using var server = new TestServer(100_000);
        using var http = DownloadHttpClientFactory.Create();
        var item = NewItem(server, dir);

        await Engine(http).RunAsync(item, NoProgress, default);

        Assert.Equal(server.Content, await File.ReadAllBytesAsync(item.FinalPath));
        Assert.Equal(0, item.SegmentCount);
        Assert.Equal(new[] { "bytes=0-0" }, server.RangeRequests);          // only the probe
    }

    [Fact]
    public async Task Interrupted_segmented_download_resumes_each_segment_from_its_own_offset()
    {
        using var dir = new TempDir();
        using var server = new TestServer(2_000_000) { FailAfterBytes = 300_000 };
        using var http = DownloadHttpClientFactory.Create();
        var engine = Engine(http, segmentRetries: 0);
        var item = NewItem(server, dir);

        await Assert.ThrowsAnyAsync<Exception>(() => engine.RunAsync(item, NoProgress, default));

        Assert.Equal(4, item.SegmentCount);                                  // plan is kept for the resume
        Assert.NotEmpty(Directory.GetFiles(Path.GetDirectoryName(item.TempPath)!, "*.seg*"));
        Assert.False(File.Exists(item.FinalPath));
        server.RangeRequests.Clear();

        await engine.RunAsync(item, NoProgress, default);

        Assert.Equal(server.Content, await File.ReadAllBytesAsync(item.FinalPath));
        Assert.Empty(LeftoverTempFiles(item));
    }

    [Fact]
    public async Task Dropped_connections_inside_a_segment_are_healed_by_in_engine_retries()
    {
        using var dir = new TempDir();
        using var server = new TestServer(2_000_000) { FailAfterBytes = 200_000 };
        using var http = DownloadHttpClientFactory.Create();
        var item = NewItem(server, dir);

        await Engine(http, segmentRetries: 3).RunAsync(item, NoProgress, default);

        Assert.Equal(server.Content, await File.ReadAllBytesAsync(item.FinalPath));
    }

    [Fact]
    public async Task Changed_remote_file_discards_old_segments_and_restarts_with_a_new_plan()
    {
        using var dir = new TempDir();
        using var server = new TestServer(2_000_000) { FailAfterBytes = 300_000 };
        using var http = DownloadHttpClientFactory.Create();
        var engine = Engine(http, segmentRetries: 0);
        var item = NewItem(server, dir);

        await Assert.ThrowsAnyAsync<Exception>(() => engine.RunAsync(item, NoProgress, default));

        var changed = TestServer.MakeContent(1_200_000, seed: 2);
        server.Content = changed;
        server.ETag = "\"v2\"";

        await engine.RunAsync(item, NoProgress, default);

        Assert.Equal(changed, await File.ReadAllBytesAsync(item.FinalPath));
        Assert.Equal(changed.Length, item.TotalBytes);
        Assert.Equal("\"v2\"", item.ETag);
    }

    [Fact]
    public async Task Wrong_content_range_is_never_trusted()
    {
        using var dir = new TempDir();
        using var server = new TestServer(1_000_000) { BadContentRange = true };
        using var http = DownloadHttpClientFactory.Create();
        var item = NewItem(server, dir);

        await Assert.ThrowsAsync<DownloadException>(() => Engine(http).RunAsync(item, NoProgress, default));

        Assert.False(File.Exists(item.FinalPath));
        Assert.Empty(LeftoverTempFiles(item));
    }

    [Fact]
    public async Task Expired_urls_fail_with_403_and_are_not_treated_as_retryable()
    {
        using var dir = new TempDir();
        using var server = new TestServer(1_000_000) { FailStatus = 403, FailStatusTimes = 100, FailStatusSkip = 1 }; // probe passes
        using var http = DownloadHttpClientFactory.Create();
        var item = NewItem(server, dir);

        var ex = await Assert.ThrowsAsync<DownloadException>(() => Engine(http).RunAsync(item, NoProgress, default));

        Assert.Equal(System.Net.HttpStatusCode.Forbidden, ex.StatusCode);
        Assert.False(ex.IsTransient);
        Assert.False(RetryPolicy.IsRetryable(ex));
    }

    [Fact]
    public async Task Server_overload_is_reported_as_transient_with_its_retry_after()
    {
        using var dir = new TempDir();
        using var server = new TestServer(10_000) { FailStatus = 503, FailStatusTimes = 1, RetryAfterSeconds = 7 };
        using var http = DownloadHttpClientFactory.Create();
        var item = NewItem(server, dir);

        var ex = await Assert.ThrowsAsync<DownloadException>(() =>
            new HttpDownloadEngine(http).RunAsync(item, NoProgress, default));

        Assert.True(ex.IsTransient);
        Assert.Equal(TimeSpan.FromSeconds(7), ex.RetryAfter);
    }

    [Fact]
    public async Task Cancelling_a_segmented_download_stops_all_segments()
    {
        using var dir = new TempDir();
        using var server = new TestServer(8_000_000) { ChunkDelayMs = 5 };
        using var http = DownloadHttpClientFactory.Create();
        var item = NewItem(server, dir);
        using var cts = new CancellationTokenSource(400);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Engine(http).RunAsync(item, NoProgress, cts.Token));

        Assert.False(File.Exists(item.FinalPath));
        Assert.True(item.DownloadedBytes < server.Content.Length);
    }

    [Fact]
    public async Task Speed_limit_slows_the_transfer_and_keeps_data_intact()
    {
        using var dir = new TempDir();
        using var server = new TestServer(400_000);
        using var http = DownloadHttpClientFactory.Create();
        var item = NewItem(server, dir);
        var limiter = new SpeedLimiter { BytesPerSecond = 200 * 1024 };

        var clock = Stopwatch.StartNew();
        await Engine(http, connections: 1, limiter: limiter).RunAsync(item, NoProgress, default);
        clock.Stop();

        Assert.True(clock.Elapsed > TimeSpan.FromSeconds(1.3), $"finished in {clock.Elapsed.TotalSeconds:0.0}s");
        Assert.Equal(server.Content, await File.ReadAllBytesAsync(item.FinalPath));
    }

    [Fact]
    public async Task Speed_limit_is_shared_across_segments()
    {
        using var dir = new TempDir();
        using var server = new TestServer(400_000);
        using var http = DownloadHttpClientFactory.Create();
        var item = NewItem(server, dir);
        var limiter = new SpeedLimiter { BytesPerSecond = 200 * 1024 };

        var clock = Stopwatch.StartNew();
        await Engine(http, connections: 4, limiter: limiter).RunAsync(item, NoProgress, default);
        clock.Stop();

        Assert.Equal(4, item.SegmentCount);
        Assert.True(clock.Elapsed > TimeSpan.FromSeconds(1.3), $"4 connections still obey one budget: {clock.Elapsed.TotalSeconds:0.0}s");
        Assert.Equal(server.Content, await File.ReadAllBytesAsync(item.FinalPath));
    }
}

public class LimiterAndRetryPolicyTests
{
    [Fact]
    public async Task Unlimited_limiter_never_waits()
    {
        var limiter = new SpeedLimiter();
        var clock = Stopwatch.StartNew();
        for (var i = 0; i < 1000; i++) await limiter.WaitAsync(1_000_000, default);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(1));
    }

    [Fact]
    public void Backoff_doubles_up_to_the_cap()
    {
        var p = new RetryPolicy { BaseDelaySeconds = 2, MaxDelaySeconds = 10, UseJitter = false };
        Assert.Equal(TimeSpan.FromSeconds(2), p.GetDelay(1));
        Assert.Equal(TimeSpan.FromSeconds(4), p.GetDelay(2));
        Assert.Equal(TimeSpan.FromSeconds(8), p.GetDelay(3));
        Assert.Equal(TimeSpan.FromSeconds(10), p.GetDelay(4));
        Assert.Equal(TimeSpan.FromSeconds(10), p.GetDelay(30));
    }

    [Fact]
    public void Retry_after_beats_backoff_but_is_capped()
    {
        var p = new RetryPolicy { BaseDelaySeconds = 2, UseJitter = false };
        Assert.Equal(TimeSpan.FromSeconds(30), p.GetDelay(1, TimeSpan.FromSeconds(30)));
        Assert.Equal(TimeSpan.FromSeconds(RetryPolicy.MaxRetryAfterSeconds), p.GetDelay(1, TimeSpan.FromDays(2)));
        Assert.Equal(TimeSpan.Zero, p.GetDelay(1, TimeSpan.FromSeconds(-5)));
    }

    [Fact]
    public void Jitter_stays_within_twenty_percent()
    {
        var p = new RetryPolicy { BaseDelaySeconds = 10, UseJitter = true };
        for (var i = 0; i < 200; i++)
            Assert.InRange(p.GetDelay(1).TotalSeconds, 8.0, 12.0);
    }

    [Theory]
    [InlineData(System.Net.HttpStatusCode.ServiceUnavailable, true)]
    [InlineData(System.Net.HttpStatusCode.TooManyRequests, true)]
    [InlineData(System.Net.HttpStatusCode.BadGateway, true)]
    [InlineData(System.Net.HttpStatusCode.Forbidden, false)]
    [InlineData(System.Net.HttpStatusCode.NotFound, false)]
    [InlineData(System.Net.HttpStatusCode.Gone, false)]
    [InlineData(System.Net.HttpStatusCode.Unauthorized, false)]
    public void Only_transient_http_statuses_are_retried(System.Net.HttpStatusCode code, bool expected) =>
        Assert.Equal(expected, RetryPolicy.IsTransientStatus(code));

    [Fact]
    public void Exception_classification()
    {
        Assert.True(RetryPolicy.IsRetryable(new IOException("connection reset")));
        Assert.True(RetryPolicy.IsRetryable(new HttpRequestException("boom")));
        Assert.True(RetryPolicy.IsRetryable(new DownloadException("truncated") { IsTransient = true }));
        Assert.False(RetryPolicy.IsRetryable(new DownloadException("disk full")));
        Assert.False(RetryPolicy.IsRetryable(new FileNotFoundException()));
        Assert.False(RetryPolicy.IsRetryable(new OperationCanceledException()));
        Assert.False(RetryPolicy.IsRetryable(new InvalidOperationException()));
    }
}
