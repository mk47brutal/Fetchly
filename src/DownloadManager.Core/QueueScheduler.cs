using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace DownloadManager.Core;

/// <summary>
/// Starts and stops queues on their weekly schedules. Edge-triggered: a queue is started when its window opens
/// and stopped when it closes; between those moments the user stays in control.
/// The schedule itself lives in the database, so it survives restarts.
/// </summary>
public sealed class QueueScheduler : IAsyncDisposable
{
    private readonly DownloadManagerService _manager;
    private readonly Func<DateTime> _clock;
    private readonly TimeSpan _interval;
    private readonly ILogger _log;
    private readonly Dictionary<string, bool> _lastState = new(StringComparer.OrdinalIgnoreCase);
    private readonly CancellationTokenSource _cts = new();
    private Task? _loop;

    public QueueScheduler(DownloadManagerService manager, Func<DateTime>? clock = null,
        TimeSpan? interval = null, ILogger? logger = null)
    {
        _manager = manager;
        _clock = clock ?? (() => DateTime.Now);
        _interval = interval ?? TimeSpan.FromSeconds(15);
        _log = logger ?? NullLogger.Instance;
    }

    public void Start() => _loop ??= Task.Run(LoopAsync);

    private async Task LoopAsync()
    {
        try
        {
            using var timer = new PeriodicTimer(_interval);
            do
            {
                try { await TickAsync().ConfigureAwait(false); }
                catch (Exception ex) { _log.LogError(ex, "Scheduler tick failed"); }
            }
            while (await timer.WaitForNextTickAsync(_cts.Token).ConfigureAwait(false));
        }
        catch (OperationCanceledException) { }
    }

    /// <summary>Evaluates every scheduled queue once. Public so tests can drive it with a fake clock.</summary>
    public async Task TickAsync()
    {
        var now = _clock();
        foreach (var queue in _manager.Queues)
        {
            if (!queue.ScheduleEnabled) { _lastState.Remove(queue.Name); continue; }

            var inside = IsInWindow(queue, now);
            if (_lastState.TryGetValue(queue.Name, out var previous) && previous == inside) continue;
            _lastState[queue.Name] = inside;

            _log.LogInformation("Queue {Queue} schedule: {State}", queue.Name, inside ? "starting" : "stopping");
            if (inside) await _manager.StartQueueAsync(queue.Name).ConfigureAwait(false);
            else await _manager.StopQueueAsync(queue.Name).ConfigureAwait(false);
        }
    }

    /// <summary>True when <paramref name="now"/> is inside the queue's window. Windows may cross midnight.</summary>
    public static bool IsInWindow(QueueInfo queue, DateTime now)
    {
        if (queue.StartTime == queue.StopTime) return false;

        var time = now.TimeOfDay;
        var today = queue.RunsOn(now.DayOfWeek);
        if (queue.StartTime < queue.StopTime)
            return today && time >= queue.StartTime && time < queue.StopTime;

        // Overnight window: the evening part belongs to today, the morning part to the day that started it.
        var yesterday = queue.RunsOn((DayOfWeek)(((int)now.DayOfWeek + 6) % 7));
        return (today && time >= queue.StartTime) || (yesterday && time < queue.StopTime);
    }

    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        if (_loop is not null)
        {
            try { await _loop.ConfigureAwait(false); } catch (OperationCanceledException) { }
        }
        _cts.Dispose();
    }
}
