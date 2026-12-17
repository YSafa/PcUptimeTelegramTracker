namespace PcUptimeTelegramTracker.Worker.Models;

// Represents one completed PC session: from boot to the next shutdown/crash.
public class SessionSummary
{
    public DateTime StartTime { get; set; }
    public DateTime EndTime { get; set; }
    public TimeSpan AwakeDuration { get; set; }
    public TimeSpan SleepDuration { get; set; }
    public bool EndedCleanly { get; set; }

    // The awake stretches of the session, used to intersect with presence.
    public List<(DateTime Start, DateTime End)> AwakeIntervals { get; set; } = new();

    // Awake time with the user logged in and unlocked; null if unknown
    // (no presence data for this session).
    public TimeSpan? PresentDuration { get; set; }

    public TimeSpan TotalDuration => EndTime - StartTime;
}
