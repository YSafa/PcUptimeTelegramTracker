namespace PcUptimeTelegramTracker.Worker.Models;

// Strongly-typed binding for the "AppFilter" section in appsettings.json.
public class AppFilterSettings
{
    // Process names (without .exe, case-insensitive) never shown in the
    // top-apps list. Applied when building reports, so edits also affect
    // already-collected data, and take effect without a service restart.
    public List<string> ExcludedProcesses { get; set; } = new();
}
