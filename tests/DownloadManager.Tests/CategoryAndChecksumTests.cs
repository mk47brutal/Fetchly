using DownloadManager.Core;
using DownloadManager.Networking;
using static DownloadManager.Tests.TestHelpers;

namespace DownloadManager.Tests;

public class CategoryAndChecksumTests
{
    [Theory]
    [InlineData("movie.MP4", "Video")]
    [InlineData("song.flac", "Music")]
    [InlineData("photo.jpeg", "Images")]
    [InlineData("paper.pdf", "Documents")]
    [InlineData("game.rar", "Archives")]
    [InlineData("setup.exe", "Programs")]
    [InlineData("noextension", "Other")]
    [InlineData("weird.xyz", "Other")]
    [InlineData(null, "Other")]
    public void Categorises_by_extension(string? name, string expected) =>
        Assert.Equal(expected, FileCategories.ForFileName(name));

    private const string Hash = "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855";

    [Theory]
    [InlineData(Hash, Hash)]
    [InlineData("  E3B0C44298FC1C149AFBF4C8996FB92427AE41E4649B934CA495991B7852B855  ", Hash)]
    [InlineData(Hash + "  file.iso", Hash)]
    [InlineData("SHA256: " + Hash, Hash)]
    [InlineData("not a hash", null)]
    [InlineData("abc123", null)]
    [InlineData(null, null)]
    public void Extracts_a_single_sha256(string? text, string? expected) =>
        Assert.Equal(expected, Checksum.ExtractSha256(text));

    [Fact]
    public void Two_different_hashes_are_ambiguous() =>
        Assert.Null(Checksum.ExtractSha256(Hash + " " + new string('a', 64)));

    [Fact]
    public async Task Computes_known_sha256_of_a_file()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Root, "empty.bin");
        await File.WriteAllBytesAsync(path, []);
        Assert.Equal(Hash, await Checksum.ComputeSha256Async(path));
    }

    [Fact]
    public async Task Finished_files_go_into_category_folders_only_for_the_default_directory()
    {
        using var dir = new TempDir();
        using var server = new TestServer(20_000);
        using var http = DownloadHttpClientFactory.Create();
        var root = Path.Combine(dir.Root, "out");
        var engine = new HttpDownloadEngine(http, new EngineOptions { CategoryRoot = root });

        var inRoot = NewItem(server, dir); // file.bin => Other
        inRoot.FileName = "clip.mp4";
        inRoot.FileNameLocked = true;
        await engine.RunAsync(inRoot, NoProgress, default);
        Assert.Equal(Path.Combine(root, "Video"), inRoot.DestinationDirectory);
        Assert.True(File.Exists(inRoot.FinalPath));

        var elsewhere = NewItem(server, dir);
        elsewhere.DestinationDirectory = Path.Combine(dir.Root, "custom");
        elsewhere.FileName = "clip2.mp4";
        elsewhere.FileNameLocked = true;
        await engine.RunAsync(elsewhere, NoProgress, default);
        Assert.Equal(Path.Combine(dir.Root, "custom"), elsewhere.DestinationDirectory);
        Assert.True(File.Exists(elsewhere.FinalPath));
    }
}
