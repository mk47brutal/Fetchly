namespace DownloadManager.Core;

/// <summary>A named download queue with its own concurrency limit and optional weekly schedule.</summary>
public sealed class QueueInfo
{
    public const string MainName = "Main";
    public const int AllDays = 0b1111111;

    public string Name { get; init; } = MainName;
    /// <summary>How many downloads of this queue may transfer at the same time.</summary>
    public int MaxConcurrent { get; set; } = 3;
    /// <summary>Stopped queues keep their items Queued and start nothing.</summary>
    public bool IsRunning { get; set; } = true;
    public bool ScheduleEnabled { get; set; }
    public TimeSpan StartTime { get; set; } = TimeSpan.FromHours(2);
    public TimeSpan StopTime { get; set; } = TimeSpan.FromHours(6);
    /// <summary>Bit per DayOfWeek (Sunday = bit 0).</summary>
    public int Days { get; set; } = AllDays;

    public bool RunsOn(DayOfWeek day) => (Days & (1 << (int)day)) != 0;
}
