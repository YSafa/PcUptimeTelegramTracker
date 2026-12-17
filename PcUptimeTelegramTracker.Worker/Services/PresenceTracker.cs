using System.Diagnostics.Eventing.Reader;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using PcUptimeTelegramTracker.Worker.Storage;

namespace PcUptimeTelegramTracker.Worker.Services;

// Tracks whether the user is "at the PC": logged in and the screen unlocked.
//
// Windows doesn't log lock/unlock by default (Security 4800/4801 need an
// audit policy), so the service records those moments itself, from the
// session-change notifications the SCM delivers (see
// PresenceAwareServiceLifetime). At startup it also records the current
// state, since a delayed-auto-start service misses the initial logon.
public class PresenceTracker
{
    private readonly UsageRepository _repository;
    private readonly ILogger<PresenceTracker> _logger;

    public PresenceTracker(UsageRepository repository, ILogger<PresenceTracker> logger)
    {
        _repository = repository;
        _logger = logger;
    }

    public void OnSessionChange(SessionChangeReason reason)
    {
        bool? isPresent = reason switch
        {
            SessionChangeReason.SessionUnlock or SessionChangeReason.SessionLogon => true,
            SessionChangeReason.SessionLock or SessionChangeReason.SessionLogoff
                or SessionChangeReason.ConsoleDisconnect => false,
            _ => null
        };
        if (isPresent is null) return;

        try
        {
            _repository.AddPresenceEvent(DateTime.Now, isPresent.Value);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Kilit durumu kaydedilemedi.");
        }
    }

    // Records the state at service start (or boot), so the session has a
    // known presence state even though we missed the events before it.
    public void RecordInitialState(DateTime sessionStart)
    {
        try
        {
            var current = IsUserPresentNow();
            if (current is null) return;

            var now = DateTime.Now;
            var events = _repository.GetPresenceEvents(sessionStart, now);

            // Each session starts "away" (nobody logged in right after boot).
            var lastState = events.Count > 0 && events[^1].IsPresent;
            if (events.Count > 0 && lastState == current.Value) return;

            var timestamp = now;
            if (current.Value)
            {
                // Logged in before we started: back-date to the logon moment
                // Windows did log (Winlogon 7001), if it's newer than anything
                // we already have for this session.
                var lastKnown = events.Count > 0 ? events[^1].Timestamp : sessionStart;
                var logon = FindLastLogonSince(sessionStart);
                if (logon.HasValue && logon.Value > lastKnown && logon.Value < now) timestamp = logon.Value;
            }

            _repository.AddPresenceEvent(timestamp, current.Value);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Başlangıç kilit durumu kaydedilemedi.");
        }
    }

    // Awake time in [start, end] during which the user was logged in and
    // unlocked. Null if there's no presence data for the session (recorded
    // before this feature existed), so callers can hide the line instead of
    // showing a made-up value.
    public TimeSpan? ComputePresent(DateTime start, DateTime end, IReadOnlyList<(DateTime Start, DateTime End)> awakeIntervals)
    {
        var events = _repository.GetPresenceEvents(start, end);
        if (events.Count == 0) return null;

        var presentIntervals = new List<(DateTime Start, DateTime End)>();
        var state = false; // away at boot
        var since = start;
        foreach (var (timestamp, isPresent) in events)
        {
            if (state && timestamp > since) presentIntervals.Add((since, timestamp));
            state = isPresent;
            since = timestamp;
        }
        if (state && end > since) presentIntervals.Add((since, end));

        var total = TimeSpan.Zero;
        foreach (var awake in awakeIntervals)
        {
            foreach (var present in presentIntervals)
            {
                var overlapStart = awake.Start > present.Start ? awake.Start : present.Start;
                var overlapEnd = awake.End < present.End ? awake.End : present.End;
                if (overlapEnd > overlapStart) total += overlapEnd - overlapStart;
            }
        }
        return total;
    }

    private static DateTime? FindLastLogonSince(DateTime since)
    {
        var query = "*[System[Provider[@Name='Microsoft-Windows-Winlogon'] and EventID=7001 and " +
                    $"TimeCreated[@SystemTime>='{since.ToUniversalTime():o}']]]";
        var eventLogQuery = new EventLogQuery("System", PathType.LogName, query) { ReverseDirection = true };
        using var reader = new EventLogReader(eventLogQuery);
        using var record = reader.ReadEvent();
        return record?.TimeCreated;
    }

    // True if the console session has a logged-in, unlocked user; false if
    // locked or at the logon screen; null if it can't be determined.
    private static bool? IsUserPresentNow()
    {
        var sessionId = WTSGetActiveConsoleSessionId();
        if (sessionId == 0xFFFFFFFF) return false; // no console session attached

        if (!WTSQuerySessionInformationW(IntPtr.Zero, sessionId, WtsSessionInfoEx, out var buffer, out _))
            return null;

        try
        {
            // WTSINFOEXW: DWORD Level, then the WTSINFOEX_LEVEL1_W union member,
            // which is 8-byte aligned (it holds LARGE_INTEGERs): SessionId at 8,
            // SessionState at 12, SessionFlags at 16.
            if (Marshal.ReadInt32(buffer, 0) != 1) return null;
            var state = Marshal.ReadInt32(buffer, 12);
            var flags = Marshal.ReadInt32(buffer, 16);
            return state == WtsActive && flags == WtsSessionStateUnlock;
        }
        finally
        {
            WTSFreeMemory(buffer);
        }
    }

    private const int WtsSessionInfoEx = 25;
    private const int WtsActive = 0;
    private const int WtsSessionStateUnlock = 1;

    [DllImport("kernel32.dll")]
    private static extern uint WTSGetActiveConsoleSessionId();

    [DllImport("wtsapi32.dll", SetLastError = true)]
    private static extern bool WTSQuerySessionInformationW(IntPtr server, uint sessionId, int infoClass, out IntPtr buffer, out int bytesReturned);

    [DllImport("wtsapi32.dll")]
    private static extern void WTSFreeMemory(IntPtr memory);
}
