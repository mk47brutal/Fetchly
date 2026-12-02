namespace DownloadManager.Networking;

/// <summary>One inclusive byte range of the remote file.</summary>
public readonly record struct Segment(int Index, long Start, long End)
{
    public long Length => End - Start + 1;
}

public static class SegmentPlan
{
    /// <summary>
    /// Splits [0, total) into <paramref name="count"/> contiguous, non-overlapping ranges that cover every byte.
    /// The plan depends only on (total, count), so it can be rebuilt after a restart.
    /// </summary>
    public static IReadOnlyList<Segment> Create(long total, int count)
    {
        if (total <= 0) throw new ArgumentOutOfRangeException(nameof(total));
        if (count < 1) throw new ArgumentOutOfRangeException(nameof(count));
        count = (int)Math.Min(count, total);

        var baseSize = total / count;
        var remainder = total % count;
        var segments = new List<Segment>(count);
        long start = 0;
        for (var i = 0; i < count; i++)
        {
            var size = baseSize + (i < remainder ? 1 : 0);
            segments.Add(new Segment(i, start, start + size - 1));
            start += size;
        }
        return segments;
    }
}
