namespace PcUptimeTelegramTracker.Worker.Models;

// Strongly-typed binding for the "AppFilter" section in appsettings.json.
// Both settings are applied when building reports, so edits also affect
// already-collected data, and take effect without a service restart.
public class AppFilterSettings
{
    // Process names (without .exe, case-insensitive) never shown in the
    // top-apps list.
    public List<string> ExcludedProcesses { get; set; } = new();

    // Display name → process names (case-insensitive) shown as one app, e.g.
    // a client and its UI helper processes. CPU time is summed; open time is
    // the longest member's, since the members run at the same time.
    public Dictionary<string, List<string>> Groups { get; set; } = new();
}
