namespace DownloadManager.Core;

/// <summary>Moves a finished file into its destination folder without ever overwriting an existing file.</summary>
public static class FileFinalizer
{
    /// <param name="item">Uses DestinationDirectory and FileName; both can change (category folder, " (1)" suffix).</param>
    /// <param name="sourcePath">The completed file to move.</param>
    /// <param name="categoryRoot">When the destination is exactly this folder, the file goes into a sub-folder named after its category.</param>
    public static void MoveIntoPlace(DownloadItem item, string sourcePath, string? categoryRoot)
    {
        var dir = Path.GetFullPath(item.DestinationDirectory);

        // Auto-categorise: only for downloads going to the default folder; explicit destinations are respected.
        if (!string.IsNullOrEmpty(categoryRoot))
        {
            static string Trim(string p) => Path.GetFullPath(p).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (string.Equals(Trim(dir), Trim(categoryRoot), StringComparison.OrdinalIgnoreCase))
            {
                dir = Path.Combine(dir, FileCategories.ForFileName(item.FileName));
                item.DestinationDirectory = dir;
            }
        }

        Directory.CreateDirectory(dir);

        var name = FileNameHelper.Sanitize(item.FileName);
        var stem = Path.GetFileNameWithoutExtension(name);
        var ext = Path.GetExtension(name);
        var prefix = dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) +
                     Path.DirectorySeparatorChar;

        for (var i = 0; i < 1000; i++)
        {
            var candidate = i == 0 ? name : $"{stem} ({i}){ext}";
            var full = Path.GetFullPath(Path.Combine(dir, candidate));

            if (!full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                throw new DownloadException("Refusing to write outside the destination directory.");
            if (File.Exists(full) || Directory.Exists(full)) continue;

            try
            {
                File.Move(sourcePath, full, overwrite: false);
                item.FileName = candidate;
                return;
            }
            catch (IOException) when (File.Exists(full))
            {
                // Lost a race with another writer; try the next name.
            }
        }

        throw new DownloadException("Could not find a free file name in the destination directory.");
    }
}
