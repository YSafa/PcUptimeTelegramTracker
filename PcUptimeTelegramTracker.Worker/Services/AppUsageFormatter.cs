namespace PcUptimeTelegramTracker.Worker.Services;

// Builds the "top resource-heavy apps" block for Telegram messages.
// Apps are ranked by CPU time, but the duration shown is how long the app
// was actually open (sample count × 60s). CPU time itself is summed across
// all cores, so a game using ~2 cores for 1 hour would otherwise show "2 hours".
public static class AppUsageFormatter
{
    public const int SampleIntervalSeconds = 60;

    public static string FormatTopApps(IReadOnlyList<(string ProcessName, TimeSpan CpuTime, int ActiveSamples)> apps)
    {
        if (apps.Count == 0) return "";

        return "\n\n🔥 En çok kaynak tüketen uygulamalar:\n" +
               string.Join("\n", apps.Select((app, i) => $"{i + 1}. {FormatLine(app)}"));
    }

    private static string FormatLine((string ProcessName, TimeSpan CpuTime, int ActiveSamples) app)
    {
        // Rows recorded before the open-time counter existed have no sample count;
        // show their raw CPU time, clearly labelled, instead of a fake duration.
        if (app.ActiveSamples <= 0)
        {
            return $"{app.ProcessName} — CPU süresi {DurationFormatter.Format(app.CpuTime)}";
        }

        var openSeconds = (double)app.ActiveSamples * SampleIntervalSeconds;
        var openDuration = TimeSpan.FromSeconds(openSeconds);

        // Share of the whole machine's CPU capacity while the app was open.
        var avgPercent = app.CpuTime.TotalSeconds / (openSeconds * Environment.ProcessorCount) * 100;

        return $"{app.ProcessName} — {DurationFormatter.Format(openDuration)} açık (ort. CPU %{avgPercent:0.0})";
    }
}
