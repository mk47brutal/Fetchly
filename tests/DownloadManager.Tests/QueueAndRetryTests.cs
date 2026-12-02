using System.Diagnostics;
using DownloadManager.Core;
using DownloadManager.Storage;
using Microsoft.Data.Sqlite;
using static DownloadManager.Tests.TestHelpers;

namespace DownloadManager.Tests;

public class QueueTests
{
    [Fact]
    public async Task Queue_limit_is_respected_and_waiting_downloads_start_automatically()
    {
        await using var rig = new Rig(600_000);
        rig.Server.ChunkDelayMs = 2;
        await rig.Manager.InitializeAsync();

        var main = rig.Manager.GetQueue(QueueInfo.MainName);
        main.MaxConcurrent = 1;
        await rig.Manager.UpdateQueueAsync(main);

        var maxSeen = 0;
        rig.Manager.Changed += (_, _) =>
        {
            var n = rig.Manager.Items.Count(i => i.Status == DownloadStatus.Downloading);
            lock (rig) maxSeen = Math.Max(maxSeen, n);
        };

        for (var i = 0; i < 3; i++) await rig.Manager.AddAsync(rig.Url);

        Assert.True(await WaitUntilAsync(() => rig.Manager.Items.All(i => i.Status == DownloadStatus.Completed), 30000));
        Assert.Equal(1, maxSeen);
        Assert.All(rig.Manager.Items, i => Assert.Equal(rig.Server.Content, File.ReadAllBytes(i.FinalPath)));
    }

    [Fact]
    public async Task Stopped_queue_holds_items_and_starting_it_releases_them()
    {
        await using var rig = new Rig(300_000);
        await rig.Manager.InitializeAsync();
        var night = await rig.Manager.CreateQueueAsync("Night", maxConcurrent: 2);
        await rig.Manager.StopQueueAsync("Night");

        var item = await rig.Manager.AddAsync(rig.Url, queueName: "Night");
        await Task.Delay(200);
        Assert.Equal(DownloadStatus.Queued, item.Status);
        Assert.False(night.IsRunning);

        await rig.Manager.StartQueueAsync("Night");

        Assert.True(await WaitUntilAsync(() => item.Status == DownloadStatus.Completed));
        Assert.Equal(rig.Server.Content, await File.ReadAllBytesAsync(item.FinalPath));
    }

    [Fact]
    public async Task Stopping_a_queue_pauses_running_downloads_and_keeps_their_progress()
    {
        await using var rig = new Rig(8_000_000);
        rig.Server.ChunkDelayMs = 5;
        await rig.Manager.InitializeAsync();

        var item = await rig.Manager.AddAsync(rig.Url);
        Assert.True(await WaitUntilAsync(() => item.DownloadedBytes > 0));

        await rig.Manager.StopQueueAsync(QueueInfo.MainName);

        Assert.Equal(DownloadStatus.Queued, item.Status);
        Assert.True(item.DownloadedBytes > 0);
        Assert.True(File.Exists(item.TempPath));

        rig.Server.ChunkDelayMs = 0;
        await rig.Manager.StartQueueAsync(QueueInfo.MainName);

        Assert.True(await WaitUntilAsync(() => item.Status == DownloadStatus.Completed));
        Assert.Equal(rig.Server.Content, await File.ReadAllBytesAsync(item.FinalPath));
    }

    [Fact]
    public async Task Queue_management_validates_names_and_protects_main()
    {
        await using var rig = new Rig(1000);
        await rig.Manager.InitializeAsync();

        await rig.Manager.CreateQueueAsync("Work");
        await Assert.ThrowsAsync<ArgumentException>(() => rig.Manager.CreateQueueAsync("work"));   // case-insensitive
        await Assert.ThrowsAsync<ArgumentException>(() => rig.Manager.CreateQueueAsync("  "));
        await Assert.ThrowsAsync<ArgumentException>(() => rig.Manager.CreateQueueAsync(new string('x', 41)));
        await Assert.ThrowsAsync<InvalidOperationException>(() => rig.Manager.DeleteQueueAsync("Main"));
        await Assert.ThrowsAsync<ArgumentException>(() => rig.Manager.AddAsync(rig.Url, queueName: "Nope"));
    }

    [Fact]
    public async Task Deleting_a_queue_moves_its_downloads_to_main()
    {
        await using var rig = new Rig(1000);
        await rig.Manager.InitializeAsync();
        await rig.Manager.CreateQueueAsync("Temp");
        await rig.Manager.StopQueueAsync("Temp");
        var item = await rig.Manager.AddAsync(rig.Url, queueName: "Temp");

        await rig.Manager.DeleteQueueAsync("Temp");

        Assert.Equal(QueueInfo.MainName, item.QueueName);
        Assert.DoesNotContain(rig.Manager.Queues, q => q.Name == "Temp");
        Assert.True(await WaitUntilAsync(() => item.Status == DownloadStatus.Completed)); // Main is running, so it proceeds
    }

    [Fact]
    public async Task Queues_and_their_schedules_survive_a_restart()
    {
        await using var rig = new Rig(1000);
        await rig.Manager.InitializeAsync();
        var q = await rig.Manager.CreateQueueAsync("Night", 2);
        q.ScheduleEnabled = true;
        q.StartTime = new TimeSpan(23, 30, 0);
        q.StopTime = new TimeSpan(5, 15, 0);
        q.Days = 0b0111110; // Mon-Fri
        await rig.Manager.UpdateQueueAsync(q);
        await rig.Manager.StopQueueAsync("Night");
        var item = await rig.Manager.AddAsync(rig.Url, queueName: "Night");

        await rig.Manager.DisposeAsync();
        rig.Restart();
        await rig.Manager.InitializeAsync();

        var reloaded = rig.Manager.GetQueue("Night");
        Assert.Equal(2, reloaded.MaxConcurrent);
        Assert.True(reloaded.ScheduleEnabled);
        Assert.False(reloaded.IsRunning);
        Assert.Equal(new TimeSpan(23, 30, 0), reloaded.StartTime);
        Assert.Equal(new TimeSpan(5, 15, 0), reloaded.StopTime);
        Assert.Equal(0b0111110, reloaded.Days);
        Assert.Equal("Night", rig.Manager.Get(item.Id).QueueName);
        Assert.Equal(DownloadStatus.Queued, rig.Manager.Get(item.Id).Status);
    }
}

public class SchedulerTests
{
    private static QueueInfo Window(string start, string stop, int days = QueueInfo.AllDays) => new()
    {
        ScheduleEnabled = true,
        StartTime = TimeSpan.Parse(start),
        StopTime = TimeSpan.Parse(stop),
        Days = days,
    };

    // 2026-11-09 is a Monday, 11-13 a Friday, 11-14 a Saturday.
    [Theory]
    [InlineData("02:00", "06:00", "2026-11-09 01:59", false)]
    [InlineData("02:00", "06:00", "2026-11-09 02:00", true)]    // start is inclusive
    [InlineData("02:00", "06:00", "2026-11-09 05:59", true)]
    [InlineData("02:00", "06:00", "2026-11-09 06:00", false)]   // stop is exclusive
    [InlineData("22:00", "06:00", "2026-11-09 23:00", true)]    // overnight window, evening part
    [InlineData("22:00", "06:00", "2026-11-10 03:00", true)]    // ... morning part
    [InlineData("22:00", "06:00", "2026-11-10 12:00", false)]
    public void Window_boundaries(string start, string stop, string now, bool expected) =>
        Assert.Equal(expected, QueueScheduler.IsInWindow(Window(start, stop), DateTime.Parse(now)));

    [Fact]
    public void Days_filter_applies_and_overnight_windows_belong_to_the_day_they_started()
    {
        var fridayOnly = Window("22:00", "06:00", days: 1 << (int)DayOfWeek.Friday);

        Assert.True(QueueScheduler.IsInWindow(fridayOnly, DateTime.Parse("2026-11-13 23:00")));   // Friday night
        Assert.True(QueueScheduler.IsInWindow(fridayOnly, DateTime.Parse("2026-11-14 03:00")));   // Saturday morning, still Friday's window
        Assert.False(QueueScheduler.IsInWindow(fridayOnly, DateTime.Parse("2026-11-14 23:00")));  // Saturday night: not scheduled
        Assert.False(QueueScheduler.IsInWindow(fridayOnly, DateTime.Parse("2026-11-13 03:00")));  // Friday morning belongs to Thursday's window
    }

    [Fact]
    public void Equal_start_and_stop_means_never()
    {
        var q = Window("03:00", "03:00");
        Assert.False(QueueScheduler.IsInWindow(q, DateTime.Parse("2026-11-09 03:00")));
    }

    [Fact]
    public async Task Scheduler_starts_the_queue_when_the_window_opens_and_stops_it_when_it_closes()
    {
        await using var rig = new Rig(300_000);
        await rig.Manager.InitializeAsync();
        var now = DateTime.Parse("2026-11-09 01:00");
        var scheduler = new QueueScheduler(rig.Manager, () => now);

        var main = rig.Manager.GetQueue(QueueInfo.MainName);
        main.ScheduleEnabled = true;
        main.StartTime = TimeSpan.FromHours(2);
        main.StopTime = TimeSpan.FromHours(6);
        await rig.Manager.UpdateQueueAsync(main);

        await scheduler.TickAsync();                              // 01:00 - outside the window
        Assert.False(main.IsRunning);

        var item = await rig.Manager.AddAsync(rig.Url);
        await Task.Delay(150);
        Assert.Equal(DownloadStatus.Queued, item.Status);         // waits for the schedule

        now = DateTime.Parse("2026-11-09 03:00");
        await scheduler.TickAsync();                              // window open
        Assert.True(main.IsRunning);
        Assert.True(await WaitUntilAsync(() => item.Status == DownloadStatus.Completed));

        now = DateTime.Parse("2026-11-09 07:00");
        await scheduler.TickAsync();                              // window closed
        Assert.False(main.IsRunning);
    }

    [Fact]
    public async Task Scheduler_does_not_fight_the_user_between_transitions()
    {
        await using var rig = new Rig(1000);
        await rig.Manager.InitializeAsync();
        var now = DateTime.Parse("2026-11-09 03:00");
        var scheduler = new QueueScheduler(rig.Manager, () => now);
        var main = rig.Manager.GetQueue(QueueInfo.MainName);
        main.ScheduleEnabled = true;
        main.StartTime = TimeSpan.FromHours(2);
        main.StopTime = TimeSpan.FromHours(6);
        await rig.Manager.UpdateQueueAsync(main);

        await scheduler.TickAsync();
        Assert.True(main.IsRunning);

        await rig.Manager.StopQueueAsync(QueueInfo.MainName);      // user pauses the queue inside the window
        await scheduler.TickAsync();                               // no transition -> scheduler leaves it alone
        Assert.False(main.IsRunning);
    }
}

public class RetryIntegrationTests
{
    [Fact]
    public async Task Dropped_connection_is_retried_and_resumes_from_the_partial_file()
    {
        await using var rig = new Rig(1_000_000);
        rig.Options.Retry.MaxRetries = 3;
        await rig.Manager.InitializeAsync();
        rig.Server.FailAfterBytes = 300_000;

        var item = await rig.Manager.AddAsync(rig.Url);
        await rig.Manager.WaitAsync(item.Id);
        Assert.True(await WaitUntilAsync(() => item.Status == DownloadStatus.Completed));

        Assert.Equal(rig.Server.Content, await File.ReadAllBytesAsync(item.FinalPath));
        Assert.Null(item.StatusNote);
    }

    [Fact]
    public async Task Server_retry_after_is_honoured()
    {
        await using var rig = new Rig(100_000);
        rig.Options.Retry.MaxRetries = 2;
        await rig.Manager.InitializeAsync();
        rig.Server.FailStatus = 503;
        rig.Server.FailStatusTimes = 1;
        rig.Server.RetryAfterSeconds = 1;

        var clock = Stopwatch.StartNew();
        var item = await rig.Manager.AddAsync(rig.Url);
        Assert.True(await WaitUntilAsync(() => item.Status == DownloadStatus.Completed, 20000));
        clock.Stop();

        Assert.True(clock.Elapsed >= TimeSpan.FromSeconds(0.9), $"waited only {clock.Elapsed.TotalSeconds:0.00}s");
        Assert.Equal(rig.Server.Content, await File.ReadAllBytesAsync(item.FinalPath));
    }

    [Fact]
    public async Task Permanent_errors_fail_immediately_without_retrying()
    {
        await using var rig = new Rig(10);
        rig.Options.Retry.MaxRetries = 5;
        rig.Options.Retry.BaseDelaySeconds = 5;      // would be obvious if a retry were attempted
        await rig.Manager.InitializeAsync();

        var clock = Stopwatch.StartNew();
        var item = await rig.Manager.AddAsync(new Uri(rig.Server.BaseUri, "missing").AbsoluteUri);
        Assert.True(await WaitUntilAsync(() => item.Status == DownloadStatus.Failed, 5000));

        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(3));
        Assert.Contains("404", item.ErrorMessage);
    }

    [Fact]
    public async Task Retries_are_limited_and_the_final_failure_is_reported()
    {
        await using var rig = new Rig(10_000);
        rig.Options.Retry.MaxRetries = 2;
        rig.Options.Retry.BaseDelaySeconds = 0.01;
        await rig.Manager.InitializeAsync();
        rig.Server.FailStatus = 503;
        rig.Server.FailStatusTimes = 100;

        var item = await rig.Manager.AddAsync(rig.Url);

        Assert.True(await WaitUntilAsync(() => item.Status == DownloadStatus.Failed, 10000));
        Assert.Contains("503", item.ErrorMessage);
        Assert.Null(item.StatusNote);
    }

    [Fact]
    public async Task Pausing_during_a_retry_wait_pauses_the_download()
    {
        await using var rig = new Rig(10_000);
        rig.Options.Retry.MaxRetries = 3;
        rig.Options.Retry.BaseDelaySeconds = 30;
        await rig.Manager.InitializeAsync();
        rig.Server.FailStatus = 503;
        rig.Server.FailStatusTimes = 1;

        var item = await rig.Manager.AddAsync(rig.Url);
        Assert.True(await WaitUntilAsync(() => item.StatusNote != null, 5000));
        Assert.Contains("Retrying", item.StatusNote);

        await rig.Manager.PauseAsync(item.Id);

        Assert.Equal(DownloadStatus.Paused, item.Status);
    }
}

public class SegmentedManagerTests
{
    [Fact]
    public async Task Manager_downloads_with_several_connections()
    {
        await using var rig = new Rig(2_000_000, connections: 4);
        await rig.Manager.InitializeAsync();

        var item = await rig.Manager.AddAsync(rig.Url);
        Assert.True(await WaitUntilAsync(() => item.Status == DownloadStatus.Completed, 30000));

        Assert.Equal(4, item.SegmentCount);
        Assert.Equal(rig.Server.Content, await File.ReadAllBytesAsync(item.FinalPath));
    }

    [Fact]
    public async Task Paused_segmented_download_resumes_after_an_application_restart()
    {
        await using var rig = new Rig(8_000_000, connections: 4);
        rig.Server.ChunkDelayMs = 5;
        await rig.Manager.InitializeAsync();

        var item = await rig.Manager.AddAsync(rig.Url);
        Assert.True(await WaitUntilAsync(() => item.DownloadedBytes > 200_000));
        await rig.Manager.PauseAsync(item.Id);
        Assert.Equal(DownloadStatus.Paused, item.Status);

        await rig.Manager.DisposeAsync();
        rig.Restart();
        rig.Server.ChunkDelayMs = 0;
        await rig.Manager.InitializeAsync();

        var reloaded = rig.Manager.Get(item.Id);
        Assert.Equal(4, reloaded.SegmentCount);
        Assert.Equal(DownloadStatus.Paused, reloaded.Status);

        await rig.Manager.StartAsync(item.Id);
        Assert.True(await WaitUntilAsync(() => reloaded.Status == DownloadStatus.Completed, 30000));
        Assert.Equal(rig.Server.Content, await File.ReadAllBytesAsync(reloaded.FinalPath));
    }

    [Fact]
    public async Task Cancel_removes_segment_files_too()
    {
        await using var rig = new Rig(8_000_000, connections: 4);
        rig.Server.ChunkDelayMs = 5;
        await rig.Manager.InitializeAsync();

        var item = await rig.Manager.AddAsync(rig.Url);
        Assert.True(await WaitUntilAsync(() => item.DownloadedBytes > 100_000));

        await rig.Manager.CancelAsync(item.Id);

        Assert.Equal(DownloadStatus.Cancelled, item.Status);
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(item.TempPath)!));
    }
}

public class SettingsAndMigrationTests
{
    [Fact]
    public async Task Settings_are_normalised_applied_and_persisted()
    {
        await using var rig = new Rig(10);
        await rig.Manager.InitializeAsync();
        var engine = new EngineOptions();
        var limiter = new SpeedLimiter();
        var options = new DownloadManagerOptions();
        var store = new AppSettingsStore(rig.Repo, engine, limiter, options);

        await store.SaveAsync(new AppSettings { MaxConnections = 99, SpeedLimitKBps = 500, MaxRetries = 7, RetryBaseDelaySeconds = 3 });

        Assert.Equal(16, engine.MaxConnections);                    // clamped
        Assert.Equal(500 * 1024, limiter.BytesPerSecond);
        Assert.Equal(7, options.Retry.MaxRetries);
        Assert.Equal(3, options.Retry.BaseDelaySeconds);

        var engine2 = new EngineOptions();
        var again = new AppSettingsStore(rig.Repo, engine2, new SpeedLimiter(), new DownloadManagerOptions());
        await again.LoadAsync();
        Assert.Equal(16, engine2.MaxConnections);
        Assert.Equal(500, again.Current.SpeedLimitKBps);
    }

    [Fact]
    public async Task Corrupt_or_missing_settings_fall_back_to_defaults()
    {
        await using var rig = new Rig(10);
        await rig.Manager.InitializeAsync();
        await rig.Repo.SetSettingAsync("app.settings", "{ not json");

        var engine = new EngineOptions();
        var store = new AppSettingsStore(rig.Repo, engine, new SpeedLimiter(), new DownloadManagerOptions());
        await store.LoadAsync();

        Assert.Equal(new AppSettings().MaxConnections, store.Current.MaxConnections);
        Assert.Equal(new AppSettings().MaxConnections, engine.MaxConnections);
    }

    [Fact]
    public void Normalisation_rejects_out_of_range_values()
    {
        var s = new AppSettings { MaxConnections = 0, SpeedLimitKBps = -5, MaxRetries = 500, RetryBaseDelaySeconds = double.NaN }.Normalized();
        Assert.Equal(1, s.MaxConnections);
        Assert.Equal(0, s.SpeedLimitKBps);
        Assert.Equal(20, s.MaxRetries);
        Assert.Equal(2, s.RetryBaseDelaySeconds);
    }

    [Fact]
    public async Task Version_1_databases_upgrade_in_place_and_keep_their_downloads()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Root, "old.sqlite");
        var id = Guid.NewGuid();

        // The exact schema shipped in version 1 (before segments, queues and settings existed).
        await using (var conn = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            await conn.OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = $"""
                CREATE TABLE downloads (
                    id TEXT NOT NULL PRIMARY KEY, url TEXT NOT NULL, file_name TEXT NOT NULL,
                    file_name_locked INTEGER NOT NULL DEFAULT 0, destination_directory TEXT NOT NULL, temp_path TEXT NOT NULL,
                    status INTEGER NOT NULL, total_bytes INTEGER NOT NULL DEFAULT -1, downloaded_bytes INTEGER NOT NULL DEFAULT 0,
                    accepts_ranges INTEGER NOT NULL DEFAULT 0, etag TEXT, last_modified TEXT, error_message TEXT,
                    created_at TEXT NOT NULL, completed_at TEXT);
                CREATE INDEX ix_downloads_status ON downloads(status);
                INSERT INTO downloads (id, url, file_name, destination_directory, temp_path, status, total_bytes, downloaded_bytes, created_at)
                VALUES ('{id:D}', 'https://example.com/old.zip', 'old.zip', 'C:\Downloads', 'C:\Temp\old.part', 2, 1000, 400, '2026-01-01T00:00:00.0000000+00:00');
                PRAGMA user_version = 1;
                """;
            await cmd.ExecuteNonQueryAsync();
        }

        var repo = new SqliteDownloadRepository(path);
        await repo.InitializeAsync();

        var old = await repo.GetAsync(id);
        Assert.NotNull(old);
        Assert.Equal("old.zip", old.FileName);
        Assert.Equal(400, old.DownloadedBytes);
        Assert.Equal(0, old.SegmentCount);
        Assert.Equal(QueueInfo.MainName, old.QueueName);
        Assert.Empty(await repo.ListQueuesAsync());

        await repo.SetSettingAsync("k", "v");
        Assert.Equal("v", await repo.GetSettingAsync("k"));
        Assert.Null(await repo.GetSettingAsync("missing"));
    }
}
