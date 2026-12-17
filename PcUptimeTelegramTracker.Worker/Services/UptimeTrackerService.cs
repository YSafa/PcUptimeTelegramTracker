using System.Diagnostics.Eventing.Reader;
using PcUptimeTelegramTracker.Worker.Models;

namespace PcUptimeTelegramTracker.Worker.Services;

// Machine power state, inferred from Windows Event Log entries.
public enum PowerState
{
    Awake,
    Asleep,
    Unknown
}

public class UptimeTrackerService : IDisposable
{
    private const string SystemLogChannel = "System";

    // (EventID, Provider) pairs we care about. We filter by provider too,
    // because event IDs are not unique across providers within the System log
    // (e.g. ID 27 also exists under an unrelated Eventlog-channel-init source).
    //
    // 42/1/41  -> Kernel-Power: sleep, resume, unexpected shutdown.
    // 27       -> Kernel-Boot: system boot, fired for ANY boot type
    //             (cold boot, Fast Startup, resume-from-hibernate) — unlike
    //             6005, which Fast Startup can skip entirely.
    // 1074     -> User32: user clicked Shut down/Restart. Fired at click time,
    //             before any hibernation write, so it's reliable even with
    //             Fast Startup enabled — unlike 6006.
    private static readonly (int EventId, string Provider)[] RelevantEvents =
    {
        (42, "Microsoft-Windows-Kernel-Power"),
        (1, "Microsoft-Windows-Kernel-Power"),
        (1, "Microsoft-Windows-Power-Troubleshooter"),
        (41, "Microsoft-Windows-Kernel-Power"),
        (27, "Microsoft-Windows-Kernel-Boot"),
        (1074, "USER32")
    };

    private readonly ILogger<UptimeTrackerService> _logger;
    private readonly DailyUsageSummary _summary = new();

    private PowerState _currentState = PowerState.Unknown;
    private DateTime _lastTransitionTime;
    
    
    // Raised when a new boot (Event 27) is observed WHILE this process is
    // already running — this happens with Fast Startup, where the service
    // process survives shutdown/startup as a hibernated-and-resumed Session 0
    // process instead of actually restarting. We use this to manually trigger
    // the "check for a session to report" logic that would normally only run
    // once at process startup.
    public event Action<DateTime>? BootDetected;
    
    private EventLogWatcher? _watcher;

    public UptimeTrackerService(ILogger<UptimeTrackerService> logger)
    {
        _logger = logger;
    }

    public DailyUsageSummary Summary => _summary;

    // Step 1: reconstruct today's timeline from the event log so a service
    // restart doesn't lose data collected earlier in the day.
    public void LoadTodaysHistory()
    {
        var todayStart = DateTime.Today;

        var stateBeforeToday = FindMostRecentStateBefore(todayStart);
        _currentState = stateBeforeToday;
        _lastTransitionTime = todayStart;

        foreach (var (timestamp, eventId) in ReadEventsSince(todayStart))
        {
            ApplyTransition(timestamp, eventId);
        }

        _logger.LogInformation(
            "Geçmiş yüklendi. Uyanık: {Awake}, Uykuda: {Sleep}, Bilinmiyor: {Unknown}",
            _summary.TotalAwakeTime, _summary.TotalSleepTime, _summary.TotalUnknownTime);
    }

    // Step 2: subscribe to new events going forward — no polling, purely push-based.
    public void StartLiveWatching()
    {
        var query = BuildQuery(DateTime.Now);
        var eventLogQuery = new EventLogQuery(SystemLogChannel, PathType.LogName, query);
        _watcher = new EventLogWatcher(eventLogQuery);
        _watcher.EventRecordWritten += OnEventRecordWritten;
        _watcher.Enabled = true;

        _logger.LogInformation("Canlı olay dinleme başladı.");
    }

    private void OnEventRecordWritten(object? sender, EventRecordWrittenEventArgs e)
    {
        if (e.EventRecord is null) return;

        var timestamp = e.EventRecord.TimeCreated ?? DateTime.Now;
        var eventId = e.EventRecord.Id;

        ApplyTransition(timestamp, eventId);

        if (eventId == 27)
        {
            BootDetected?.Invoke(timestamp);
        }
    }

    private void ApplyTransition(DateTime timestamp, int eventId)
    {
        var elapsed = timestamp - _lastTransitionTime;
        if (elapsed > TimeSpan.Zero)
        {
            switch (_currentState)
            {
                case PowerState.Awake: _summary.TotalAwakeTime += elapsed; break;
                case PowerState.Asleep: _summary.TotalSleepTime += elapsed; break;
                case PowerState.Unknown: _summary.TotalUnknownTime += elapsed; break;
            }
        }

        _currentState = eventId switch
        {
            42 => PowerState.Asleep,     // entering sleep
            1 => PowerState.Awake,        // resumed from sleep
            27 => PowerState.Awake,       // system booted (any boot type)
            41 => PowerState.Unknown,     // unexpected shutdown
            1074 => PowerState.Unknown,   // user-initiated shutdown/restart
            _ => _currentState
        };
        _lastTransitionTime = timestamp;
    }

    private PowerState FindMostRecentStateBefore(DateTime cutoff)
    {
        var lookbackStart = cutoff.AddDays(-7);
        var query = BuildQuery(lookbackStart, cutoff);
        var eventLogQuery = new EventLogQuery(SystemLogChannel, PathType.LogName, query) { ReverseDirection = true };

        using var reader = new EventLogReader(eventLogQuery);
        var record = reader.ReadEvent();
        if (record is null) return PowerState.Unknown;

        return record.Id switch
        {
            42 => PowerState.Asleep,
            1 or 27 => PowerState.Awake,
            _ => PowerState.Unknown
        };
    }

    private IEnumerable<(DateTime Timestamp, int EventId)> ReadEventsSince(DateTime since)
    {
        var query = BuildQuery(since);
        var eventLogQuery = new EventLogQuery(SystemLogChannel, PathType.LogName, query);
        using var reader = new EventLogReader(eventLogQuery);

        var results = new List<(DateTime, int)>();
        EventRecord? record;
        while ((record = reader.ReadEvent()) != null)
        {
            if (record.TimeCreated.HasValue)
                results.Add((record.TimeCreated.Value, record.Id));
        }

        // EventLogReader returns events in chronological order by default
        // (ReverseDirection defaults to false) — no reversal needed.
        return results;
    }

    private string BuildQuery(DateTime from, DateTime? to = null)
    {
        var idFilter = string.Join(" or ",
            RelevantEvents.Select(e => $"(Provider[@Name='{e.Provider}'] and EventID={e.EventId})"));

        var fromUtc = from.ToUniversalTime().ToString("o");
        var timeFilter = $"TimeCreated[@SystemTime>='{fromUtc}'";
        if (to.HasValue)
        {
            timeFilter += $" and @SystemTime<='{to.Value.ToUniversalTime():o}'";
        }
        timeFilter += "]";

        return $"*[System[({idFilter}) and {timeFilter}]]";
    }

    // Reconstructs the most recently completed session (boot -> shutdown/crash)
    // that happened before the current boot, using event log history.
    public SessionSummary? DetermineLastCompletedSession()
    {
        var lookbackStart = DateTime.Now.AddDays(-30);
        var events = ReadEventsSince(lookbackStart).ToList();

        var currentBootIndex = -1;
        for (var i = events.Count - 1; i >= 0; i--)
        {
            if (events[i].EventId == 27) { currentBootIndex = i; break; }
        }
        if (currentBootIndex <= 0) return null;

        var sessionEndEvent = events[currentBootIndex - 1];
        var sessionEndTime = sessionEndEvent.Timestamp;
        
        // Only a genuine EventID 41 (Kernel-Power unexpected shutdown) counts as "unclean".
        // Both 1074 (user clicked shut down/restart) and 42 (Fast Startup's hybrid
        // shutdown enters a sleep-like state as its final logged step) are normal endings.
        var endedCleanly = sessionEndEvent.EventId != 41;

        var startIndex = -1;
        for (var i = currentBootIndex - 1; i >= 0; i--)
        {
            if (events[i].EventId == 27) { startIndex = i; break; }
        }
        if (startIndex == -1) return null;

        var sessionStartTime = events[startIndex].Timestamp;
        var (awake, asleep, awakeIntervals) = ComputeAwakeAsleep(events, startIndex, currentBootIndex, sessionEndTime);

        return new SessionSummary
        {
            StartTime = sessionStartTime,
            EndTime = sessionEndTime,
            AwakeDuration = awake,
            SleepDuration = asleep,
            AwakeIntervals = awakeIntervals,
            EndedCleanly = endedCleanly
        };
    }

    // The session we're currently running under, from its boot up to now.
    // Used for on-demand bot reports (/simdi, /bugun, /hafta).
    public SessionSummary GetCurrentSessionSoFar()
    {
        var now = DateTime.Now;
        var events = ReadEventsSince(now.AddDays(-30)).ToList();

        var bootIndex = -1;
        for (var i = events.Count - 1; i >= 0; i--)
        {
            if (events[i].EventId == 27) { bootIndex = i; break; }
        }

        if (bootIndex == -1)
        {
            // Shouldn't normally happen (boot older than 30 days / log cleared).
            return new SessionSummary { StartTime = now, EndTime = now, EndedCleanly = true };
        }

        var (awake, asleep, awakeIntervals) = ComputeAwakeAsleep(events, bootIndex, events.Count, now);
        return new SessionSummary
        {
            StartTime = events[bootIndex].Timestamp,
            EndTime = now,
            AwakeDuration = awake,
            SleepDuration = asleep,
            AwakeIntervals = awakeIntervals,
            EndedCleanly = true
        };
    }

    // Walks sleep (42) / resume (1, 27) events in [startIndex, endIndexExclusive)
    // and splits the time from the session's boot until endTime into awake/asleep,
    // also returning the awake stretches themselves.
    private static (TimeSpan Awake, TimeSpan Asleep, List<(DateTime Start, DateTime End)> AwakeIntervals) ComputeAwakeAsleep(
        List<(DateTime Timestamp, int EventId)> events, int startIndex, int endIndexExclusive, DateTime endTime)
    {
        var awake = TimeSpan.Zero;
        var asleep = TimeSpan.Zero;
        var awakeIntervals = new List<(DateTime Start, DateTime End)>();
        var state = PowerState.Awake;
        var lastTime = events[startIndex].Timestamp;

        void Accumulate(DateTime until)
        {
            if (until <= lastTime) return;
            if (state == PowerState.Awake)
            {
                awake += until - lastTime;
                awakeIntervals.Add((lastTime, until));
            }
            else
            {
                asleep += until - lastTime;
            }
        }

        for (var i = startIndex; i < endIndexExclusive; i++)
        {
            var (timestamp, eventId) = events[i];
            if (eventId is not (42 or 1 or 27)) continue;

            Accumulate(timestamp);
            state = eventId == 42 ? PowerState.Asleep : PowerState.Awake;
            lastTime = timestamp;
        }

        Accumulate(endTime);
        return (awake, asleep, awakeIntervals);
    }

    // The start time of the boot we're currently running under — used to tag
    // live process-usage samples so they can be matched to this session later.
    public DateTime GetCurrentSessionStartTime()
    {
        var lookbackStart = DateTime.Now.AddDays(-30);
        var events = ReadEventsSince(lookbackStart).ToList();

        for (var i = events.Count - 1; i >= 0; i--)
        {
            if (events[i].EventId == 27) return events[i].Timestamp;
        }

        return DateTime.Now; // fallback, shouldn't normally happen
    }
    public void Dispose()
    {
        _watcher?.Dispose();
    }
}