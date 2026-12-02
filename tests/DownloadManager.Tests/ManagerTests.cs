using DownloadManager.Core;
using static DownloadManager.Tests.TestHelpers;

namespace DownloadManager.Tests;

public class ManagerTests
{
    [Fact]
    public async Task Add_downloads_a_real_file_and_persists_completion()
    {
        await using var rig = new Rig(1_500_000);
        await rig.Manager.InitializeAsync();

        var item = await rig.Manager.AddAsync(rig.Url);
        await rig.Manager.WaitAsync(item.Id);

        Assert.Equal(DownloadStatus.Completed, item.Status);
        Assert.Equal(rig.Server.Content, await File.ReadAllBytesAsync(item.FinalPath));

        var stored = await rig.Repo.GetAsync(item.Id);
        Assert.Equal(DownloadStatus.Completed, stored!.Status);
        Assert.NotNull(stored.CompletedAt);
    }

    [Fact]
    public async Task Pause_then_resume_completes_with_identical_bytes()
    {
        await using var rig = new Rig(8_000_000);
        rig.Server.ChunkDelayMs = 5;
        await rig.Manager.InitializeAsync();

        var item = await rig.Manager.AddAsync(rig.Url);
        Assert.True(await WaitUntilAsync(() => item.DownloadedBytes > 0));

        await rig.Manager.PauseAsync(item.Id);

        Assert.Equal(DownloadStatus.Paused, item.Status);
        Assert.InRange(item.DownloadedBytes, 1, rig.Server.Content.Length - 1);
        Assert.Equal(DownloadStatus.Paused, (await rig.Repo.GetAsync(item.Id))!.Status);
        Assert.True(File.Exists(item.TempPath));

        rig.Server.ChunkDelayMs = 0;
        await rig.Manager.StartAsync(item.Id);
        await rig.Manager.WaitAsync(item.Id);

        Assert.Equal(DownloadStatus.Completed, item.Status);
        Assert.Equal(rig.Server.Content, await File.ReadAllBytesAsync(item.FinalPath));
    }

    [Fact]
    public async Task Cancel_removes_partial_data()
    {
        await using var rig = new Rig(8_000_000);
        rig.Server.ChunkDelayMs = 5;
        await rig.Manager.InitializeAsync();

        var item = await rig.Manager.AddAsync(rig.Url);
        Assert.True(await WaitUntilAsync(() => item.DownloadedBytes > 0));

        await rig.Manager.CancelAsync(item.Id);

        Assert.Equal(DownloadStatus.Cancelled, item.Status);
        Assert.Equal(0, item.DownloadedBytes);
        Assert.False(File.Exists(item.TempPath));
        Assert.False(File.Exists(item.FinalPath));
    }

    [Fact]
    public async Task Failed_download_resumes_after_an_application_restart()
    {
        await using var rig = new Rig(2_000_000);
        await rig.Manager.InitializeAsync();
        rig.Server.FailAfterBytes = 700_000;

        var item = await rig.Manager.AddAsync(rig.Url);
        await rig.Manager.WaitAsync(item.Id);
        Assert.Equal(DownloadStatus.Failed, item.Status);
        Assert.False(string.IsNullOrEmpty(item.ErrorMessage));

        await rig.Manager.DisposeAsync();
        rig.Restart();                         // new repository + manager over the same database
        await rig.Manager.InitializeAsync();

        var reloaded = rig.Manager.Get(item.Id);
        Assert.NotSame(item, reloaded);
        Assert.Equal(DownloadStatus.Failed, reloaded.Status);
        Assert.True(reloaded.AcceptsRanges);

        await rig.Manager.StartAsync(item.Id);
        await rig.Manager.WaitAsync(item.Id);

        Assert.Equal(DownloadStatus.Completed, reloaded.Status);
        Assert.Equal(rig.Server.Content, await File.ReadAllBytesAsync(reloaded.FinalPath));
    }

    [Fact]
    public async Task Interrupted_downloads_are_recovered_as_paused()
    {
        await using var rig = new Rig(1000);
        await rig.Repo.InitializeAsync();
        var id = Guid.NewGuid();
        await rig.Repo.SaveAsync(new DownloadItem
        {
            Id = id,
            Url = rig.Url,
            FileName = "a.bin",
            DestinationDirectory = rig.OutDir,
            TempPath = Path.Combine(rig.Dir.Root, "tmp", "a.part"),
            Status = DownloadStatus.Downloading,
            DownloadedBytes = 10,
            TotalBytes = 1000,
        });

        await rig.Manager.InitializeAsync();

        Assert.Equal(DownloadStatus.Paused, rig.Manager.Get(id).Status);
        Assert.Equal(DownloadStatus.Paused, (await rig.Repo.GetAsync(id))!.Status);
    }

    [Fact]
    public async Task Add_rejects_invalid_urls()
    {
        await using var rig = new Rig(10);
        await rig.Manager.InitializeAsync();

        await Assert.ThrowsAsync<ArgumentException>(() => rig.Manager.AddAsync("ftp://example.com/a"));
        await Assert.ThrowsAsync<ArgumentException>(() => rig.Manager.AddAsync("javascript:alert(1)"));
        Assert.Empty(rig.Manager.Items);
    }

    [Fact]
    public async Task Delete_removes_record_and_optionally_the_file()
    {
        await using var rig = new Rig(10_000);
        await rig.Manager.InitializeAsync();

        var item = await rig.Manager.AddAsync(rig.Url);
        await rig.Manager.WaitAsync(item.Id);
        var path = item.FinalPath;

        await rig.Manager.DeleteAsync(item.Id, deleteFile: true);

        Assert.Empty(rig.Manager.Items);
        Assert.Null(await rig.Repo.GetAsync(item.Id));
        Assert.False(File.Exists(path));
    }
}
