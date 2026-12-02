using DownloadManager.Core;
using DownloadManager.Networking;
using DownloadManager.Storage;

namespace DownloadManager.Tests;

public sealed class TempDir : IDisposable
{
    public string Root { get; } =
        Path.Combine(Path.GetTempPath(), "fetchly-tests", Guid.NewGuid().ToString("N"));

    public TempDir() => Directory.CreateDirectory(Root);

    public void Dispose()
    {
        try { Directory.Delete(Root, recursive: true); } catch { /* best effort */ }
    }
}

internal static class TestHelpers
{
    public static readonly IProgress<DownloadProgress> NoProgress = new InlineProgress<DownloadProgress>(_ => { });

    public static DownloadItem NewItem(TestServer server, TempDir dir, string path = "file.bin")
    {
        var id = Guid.NewGuid();
        return new DownloadItem
        {
            Id = id,
            Url = new Uri(server.BaseUri, path).AbsoluteUri,
            DestinationDirectory = Path.Combine(dir.Root, "out"),
            TempPath = Path.Combine(dir.Root, "tmp", id.ToString("N") + ".part"),
        };
    }

    public static async Task<bool> WaitUntilAsync(Func<bool> condition, int timeoutMs = 15000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTime.UtcNow < deadline)
        {
            if (condition()) return true;
            await Task.Delay(20);
        }
        return condition();
    }
}

/// <summary>A full stack (server + engine + SQLite + manager) rooted in a temp directory.</summary>
internal sealed class Rig : IAsyncDisposable
{
    public TempDir Dir { get; } = new();
    public TestServer Server { get; }
    public HttpClient Http { get; } = DownloadHttpClientFactory.Create();
    public string DbPath { get; }
    public DownloadManagerOptions Options { get; }
    public EngineOptions EngineOptions { get; }
    public SpeedLimiter Limiter { get; } = new();
    public SqliteDownloadRepository Repo { get; private set; }
    public DownloadManagerService Manager { get; private set; }

    /// <param name="connections">Connections per download (1 = classic single stream).</param>
    public Rig(int contentSize, int connections = 1)
    {
        Server = new TestServer(contentSize);
        DbPath = Path.Combine(Dir.Root, "db", "fetchly.sqlite");

        Options = new DownloadManagerOptions
        {
            DefaultDirectory = OutDir,
            TempDirectory = Path.Combine(Dir.Root, "tmp"),
        };
        Options.Retry.MaxRetries = 0;            // tests opt in to retries explicitly
        Options.Retry.BaseDelaySeconds = 0.05;
        Options.Retry.UseJitter = false;

        EngineOptions = new EngineOptions { MaxConnections = connections, MinSegmentBytes = 64 * 1024 };
        (Repo, Manager) = Build();
    }

    public string Url => new Uri(Server.BaseUri, "file.bin").AbsoluteUri;
    public string OutDir => Path.Combine(Dir.Root, "out");

    /// <summary>Creates a fresh repository + manager over the same database file (simulates an app restart).</summary>
    public (SqliteDownloadRepository, DownloadManagerService) Build()
    {
        var repo = new SqliteDownloadRepository(DbPath);
        var manager = new DownloadManagerService(repo, new HttpDownloadEngine(Http, EngineOptions, Limiter), Options);
        return (repo, manager);
    }

    public void Restart() => (Repo, Manager) = Build();

    public async ValueTask DisposeAsync()
    {
        await Manager.DisposeAsync();
        Http.Dispose();
        Server.Dispose();
        Dir.Dispose();
    }
}
