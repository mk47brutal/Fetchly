namespace DownloadManager.Core;

/// <summary>Naming and cleanup of a download's temporary files: the .part file, per-segment files, merge scratch file.</summary>
public static class TempFiles
{
    public static string SegmentPath(string tempPath, int index) => $"{tempPath}.seg{index}";
    public static string MergePath(string tempPath) => tempPath + ".merge";

    public static void DeleteAll(string? tempPath)
    {
        if (string.IsNullOrEmpty(tempPath)) return;
        try
        {
            var full = Path.GetFullPath(tempPath);
            var dir = Path.GetDirectoryName(full);
            if (dir is null || !Directory.Exists(dir)) return;

            if (File.Exists(full)) File.Delete(full);
            foreach (var file in Directory.EnumerateFiles(dir, Path.GetFileName(full) + ".*"))
            {
                try { File.Delete(file); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
