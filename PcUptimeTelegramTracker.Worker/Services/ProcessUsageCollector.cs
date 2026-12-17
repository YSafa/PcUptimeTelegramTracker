using System.ComponentModel;
using System.Diagnostics;
using PcUptimeTelegramTracker.Worker.Storage;

namespace PcUptimeTelegramTracker.Worker.Services;

// Periodically samples running processes and accumulates, per process name
// (not PID, since the same app can restart with a new PID):
//  - CPU time (summed across all cores and instances — used for ranking), and
//  - how many samples the app was running in (≈ minutes it was open — used
//    for the wall-clock duration shown to the user, since CPU time on a
//    multi-core machine can exceed the real time an app was open).
public class ProcessUsageCollector
{
    private readonly ILogger<ProcessUsageCollector> _logger;
    private readonly UsageRepository _repository;
    private readonly UserAppFilter _userAppFilter = new();

    // Tracks the last-seen TotalProcessorTime per PID, so we can compute
    // deltas between samples instead of double-counting cumulative totals.
    // Rebuilt every sample so PIDs of exited processes don't pile up (and a
    // reused PID after Fast Startup doesn't get compared to a stale value).
    private Dictionary<int, TimeSpan> _lastSeenProcessorTime = new();

    // Exclude our own process — its usage isn't meaningful for "which app is heavy".
    private static readonly string SelfProcessName =
        Process.GetCurrentProcess().ProcessName;

    public ProcessUsageCollector(ILogger<ProcessUsageCollector> logger, UsageRepository repository)
    {
        _logger = logger;
        _repository = repository;
    }

    public void SampleOnce(DateTime sessionStartTime)
    {
        var processes = Process.GetProcesses();
        var cpuDeltas = new Dictionary<string, TimeSpan>();
        var seenNow = new Dictionary<int, TimeSpan>();
        _userAppFilter.BeginRound();

        foreach (var process in processes)
        {
            try
            {
                var name = process.ProcessName;
                if (name == SelfProcessName || name is "Idle" or "System" ||
                    !_userAppFilter.IsUserApp(process))
                {
                    continue;
                }

                var currentTotal = process.TotalProcessorTime;
                seenNow[process.Id] = currentTotal;

                // Every running app gets an entry, even with zero CPU delta,
                // so its "open" sample counter still advances.
                cpuDeltas.TryGetValue(name, out var sum);

                if (_lastSeenProcessorTime.TryGetValue(process.Id, out var previousTotal))
                {
                    var delta = currentTotal - previousTotal;
                    if (delta > TimeSpan.Zero) sum += delta;
                }

                cpuDeltas[name] = sum;
            }
            catch (Win32Exception)
            {
            }
            catch (InvalidOperationException)
            {
            }
            finally
            {
                process.Dispose();
            }
        }

        _lastSeenProcessorTime = seenNow;
        _userAppFilter.EndRound();

        _repository.AddAppUsageBatch(
            sessionStartTime,
            cpuDeltas.Select(kv => (kv.Key, kv.Value)).ToList());
    }
}
