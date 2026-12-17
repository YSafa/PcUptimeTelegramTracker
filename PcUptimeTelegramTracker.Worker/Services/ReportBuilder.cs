using Microsoft.Extensions.Options;
using PcUptimeTelegramTracker.Worker.Models;
using PcUptimeTelegramTracker.Worker.Storage;

namespace PcUptimeTelegramTracker.Worker.Services;

// Builds the Telegram message texts, so automatic reports (session end,
// weekly) and on-demand bot commands share one format.
public class ReportBuilder
{
    private const int TopAppCount = 5;

    private readonly UsageRepository _repository;
    private readonly UptimeTrackerService _uptimeTracker;
    private readonly IOptionsMonitor<AppFilterSettings> _appFilter;
    private readonly PresenceTracker _presenceTracker;

    public ReportBuilder(
        UsageRepository repository,
        UptimeTrackerService uptimeTracker,
        IOptionsMonitor<AppFilterSettings> appFilter,
        PresenceTracker presenceTracker)
    {
        _repository = repository;
        _uptimeTracker = uptimeTracker;
        _appFilter = appFilter;
        _presenceTracker = presenceTracker;
    }

    // Fetches all apps, drops excluded names, merges configured groups, and
    // returns the top ones by CPU time. Grouping can change the ranking, so
    // every row is needed (a session has only ~100 distinct names).
    // IOptionsMonitor re-reads appsettings.json on change, so edits apply
    // without a restart.
    private List<(string ProcessName, TimeSpan CpuTime, int ActiveSamples)> TopApps(
        Func<int, List<(string ProcessName, TimeSpan CpuTime, int ActiveSamples)>> query)
    {
        var settings = _appFilter.CurrentValue;
        var excluded = new HashSet<string>(settings.ExcludedProcesses, StringComparer.OrdinalIgnoreCase);

        var groupOf = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (displayName, members) in settings.Groups)
        {
            foreach (var member in members) groupOf[member] = displayName;
        }

        return query(int.MaxValue)
            .Where(app => !excluded.Contains(app.ProcessName))
            .GroupBy(app => groupOf.GetValueOrDefault(app.ProcessName, app.ProcessName), StringComparer.OrdinalIgnoreCase)
            .Select(g => (
                ProcessName: g.Key,
                CpuTime: g.Aggregate(TimeSpan.Zero, (sum, app) => sum + app.CpuTime),
                ActiveSamples: g.Max(app => app.ActiveSamples)))
            .OrderByDescending(app => app.CpuTime)
            .Take(TopAppCount)
            .ToList();
    }

    public string BuildPreviousSessionMessage(SessionSummary session)
    {
        var statusLine = session.EndedCleanly ? "" : "\n⚠️ Beklenmedik şekilde sonlandı";
        return
            $"💻 Önceki Oturum Özeti{statusLine}\n" +
            $"🕐 {session.StartTime:dd.MM.yyyy HH:mm:ss} → {session.EndTime:dd.MM.yyyy HH:mm:ss}\n" +
            SessionDurationLines(session) +
            AppUsageFormatter.FormatTopApps(TopApps(n => _repository.GetTopApps(session.StartTime, n)));
    }

    public string BuildCurrentSessionMessage()
    {
        var session = GetCurrentSessionWithPresence();
        return
            $"🟢 Şu Anki Oturum\n" +
            $"🕐 {session.StartTime:dd.MM.yyyy HH:mm:ss} → şimdi ({session.EndTime:HH:mm})\n" +
            SessionDurationLines(session) +
            AppUsageFormatter.FormatTopApps(TopApps(n => _repository.GetTopApps(session.StartTime, n)));
    }

    // Summary of all sessions that started at or after `from`. With
    // includeCurrentSession, the still-running session is added too (it's
    // only written to the DB once it ends). Returns null if there's nothing
    // to report.
    public string? BuildPeriodSummary(string header, DateTime from, bool includeCurrentSession, bool includeDailyBreakdown)
    {
        var sessions = _repository.GetSessionsSince(from);
        var appsCutoff = from;
        var hasCurrent = false;

        if (includeCurrentSession)
        {
            var current = GetCurrentSessionWithPresence();
            sessions.Add((current.StartTime, current.EndTime, current.AwakeDuration, current.SleepDuration, current.PresentDuration));
            hasCurrent = true;

            // Sessions are sequential, so lowering the cutoff to the current
            // session's start only pulls in that session's own app usage
            // (relevant when it started before `from`, e.g. before midnight).
            if (current.StartTime < appsCutoff) appsCutoff = current.StartTime;
        }

        if (sessions.Count == 0) return null;

        var awake = sessions.Aggregate(TimeSpan.Zero, (sum, s) => sum + s.Awake);
        var sleep = sessions.Aggregate(TimeSpan.Zero, (sum, s) => sum + s.Sleep);
        var countLine = hasCurrent
            ? $"🔢 {sessions.Count} oturum (1'i devam ediyor)"
            : $"🔢 {sessions.Count} oturum";

        // Only shown if every session has presence data — a partial sum
        // would understate "at the PC" time.
        TimeSpan? present = sessions.All(s => s.Present.HasValue)
            ? sessions.Aggregate(TimeSpan.Zero, (sum, s) => sum + s.Present!.Value)
            : null;

        var message =
            $"{header}\n" +
            $"{countLine}\n" +
            $"⏱️ Toplam açık kalma: {DurationFormatter.Format(awake + sleep)}\n" +
            $"🟢 Uyanık: {DurationFormatter.Format(awake)}\n" +
            PresenceLines(awake, present) +
            $"🌙 Uykuda: {DurationFormatter.Format(sleep)}";

        message += AppUsageFormatter.FormatTopApps(TopApps(n => _repository.GetTopAppsSince(appsCutoff, n)));

        if (includeDailyBreakdown)
        {
            var dailyTotals = sessions
                .GroupBy(s => s.StartTime.Date)
                .OrderBy(g => g.Key)
                .Select(g => (Date: g.Key, Total: g.Aggregate(TimeSpan.Zero, (sum, s) => sum + s.Awake + s.Sleep)))
                .ToList();

            message += "\n\n📅 Günlük dağılım:\n" +
                       string.Join("\n", dailyTotals.Select(d => $"{d.Date:dd.MM.yyyy} — {DurationFormatter.Format(d.Total)}"));
        }

        return message;
    }

    private static string SessionDurationLines(SessionSummary session) =>
        $"⏱️ Toplam: {DurationFormatter.Format(session.TotalDuration)}\n" +
        $"🟢 Uyanık: {DurationFormatter.Format(session.AwakeDuration)}\n" +
        PresenceLines(session.AwakeDuration, session.PresentDuration) +
        $"🌙 Uykuda: {DurationFormatter.Format(session.SleepDuration)}";

    // Splits awake time into "at the PC" and "locked / logged out". Empty when
    // presence is unknown, rather than showing a made-up value.
    private static string PresenceLines(TimeSpan awake, TimeSpan? present)
    {
        if (present is null) return "";

        var locked = awake - present.Value;
        if (locked < TimeSpan.Zero) locked = TimeSpan.Zero;

        return $"   🧑‍💻 Başında: {DurationFormatter.Format(present.Value)}\n" +
               $"   🔒 Kilitli: {DurationFormatter.Format(locked)}\n";
    }

    private SessionSummary GetCurrentSessionWithPresence()
    {
        var session = _uptimeTracker.GetCurrentSessionSoFar();
        session.PresentDuration = _presenceTracker.ComputePresent(session.StartTime, session.EndTime, session.AwakeIntervals);
        return session;
    }
}
