using DownloadManager.Core;
using DownloadManager.Storage;

namespace DownloadManager.Tests;

public class RepositoryTests
{
    [Fact]
    public async Task Round_trips_every_field_and_supports_delete()
    {
        using var dir = new TempDir();
        var repo = new SqliteDownloadRepository(Path.Combine(dir.Root, "x.sqlite"));
        await repo.InitializeAsync();

        var item = new DownloadItem
        {
            Url = "https://example.com/a.zip",
            FileName = "a.zip",
            FileNameLocked = true,
            DestinationDirectory = @"C:\Downloads",
            TempPath = @"C:\Temp\a.part",
            Status = DownloadStatus.Failed,
            TotalBytes = 123456789012,
            DownloadedBytes = 42,
            AcceptsRanges = true,
            ETag = "\"abc\"",
            LastModified = "Mon, 01 Jan 2024 00:00:00 GMT",
            ErrorMessage = "boom",
            CompletedAt = new DateTimeOffset(2025, 5, 6, 7, 8, 9, TimeSpan.Zero),
        };
        await repo.SaveAsync(item);

        var loaded = await repo.GetAsync(item.Id);
        Assert.NotNull(loaded);
        Assert.Equal(item.Url, loaded.Url);
        Assert.Equal(item.FileName, loaded.FileName);
        Assert.True(loaded.FileNameLocked);
        Assert.Equal(item.DestinationDirectory, loaded.DestinationDirectory);
        Assert.Equal(item.TempPath, loaded.TempPath);
        Assert.Equal(DownloadStatus.Failed, loaded.Status);
        Assert.Equal(item.TotalBytes, loaded.TotalBytes);
        Assert.Equal(42, loaded.DownloadedBytes);
        Assert.True(loaded.AcceptsRanges);
        Assert.Equal(item.ETag, loaded.ETag);
        Assert.Equal(item.LastModified, loaded.LastModified);
        Assert.Equal("boom", loaded.ErrorMessage);
        Assert.Equal(item.CreatedAt, loaded.CreatedAt);
        Assert.Equal(item.CompletedAt, loaded.CompletedAt);

        item.Status = DownloadStatus.Completed;      // upsert path
        await repo.SaveAsync(item);
        Assert.Single(await repo.ListAsync());
        Assert.Equal(DownloadStatus.Completed, (await repo.GetAsync(item.Id))!.Status);

        await repo.DeleteAsync(item.Id);
        Assert.Null(await repo.GetAsync(item.Id));
        Assert.Empty(await repo.ListAsync());
    }

    [Fact]
    public async Task Initialize_is_idempotent_and_keeps_data()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Root, "x.sqlite");

        var repo = new SqliteDownloadRepository(path);
        await repo.InitializeAsync();
        await repo.SaveAsync(new DownloadItem { Url = "https://example.com/a", FileName = "a" });

        var again = new SqliteDownloadRepository(path);
        await again.InitializeAsync();
        await again.InitializeAsync();
        Assert.Single(await again.ListAsync());
    }
}
