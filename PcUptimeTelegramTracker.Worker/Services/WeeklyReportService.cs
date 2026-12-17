using PcUptimeTelegramTracker.Worker.Storage;

namespace PcUptimeTelegramTracker.Worker.Services;

// Checks every hour whether 7 days have passed since the last weekly
// summary, and if so, aggregates the past week's sessions and app usage
// into a single Telegram message.
public class WeeklyReportService
{
    private static readonly TimeSpan ReportInterval = TimeSpan.FromDays(7);

    private readonly ReportBuilder _reportBuilder;
    private readonly SessionStateStore _stateStore;
    private readonly TelegramNotifier _telegramNotifier;
    private readonly ILogger<WeeklyReportService> _logger;

    public WeeklyReportService(
        ReportBuilder reportBuilder,
        SessionStateStore stateStore,
        TelegramNotifier telegramNotifier,
        ILogger<WeeklyReportService> logger)
    {
        _reportBuilder = reportBuilder;
        _stateStore = stateStore;
        _telegramNotifier = telegramNotifier;
        _logger = logger;
    }

    public async Task SendIfDueAsync(CancellationToken cancellationToken)
    {
        var lastSent = _stateStore.GetLastWeeklyReportSent();

        // First time this feature runs: start the 7-day clock from now,
        // rather than immediately sending a report for data we might not
        // fully have (e.g. right after installing the service).
        if (lastSent is null)
        {
            _stateStore.SetLastWeeklyReportSent(DateTime.Now);
            _logger.LogInformation("Haftalık özet için başlangıç zamanı ayarlandı.");
            return;
        }

        if (DateTime.Now - lastSent.Value < ReportInterval)
        {
            return;
        }

        var cutoff = lastSent.Value;
        var header =
            $"📈 Haftalık Özet\n" +
            $"🗓️ {cutoff:dd.MM.yyyy} → {DateTime.Now:dd.MM.yyyy}";

        // Scheduled report covers completed sessions only, so the running
        // session is counted once — in next week's report, after it ends.
        var message = _reportBuilder.BuildPeriodSummary(header, cutoff, includeCurrentSession: false, includeDailyBreakdown: true);

        if (message is null)
        {
            // Nothing happened this week (machine was off the whole time, etc.)
            // — still move the clock forward so we don't check every tick.
            _stateStore.SetLastWeeklyReportSent(DateTime.Now);
            return;
        }

        // Retry like the session report (the network may not be up yet right
        // after boot), and only mark it sent on success — otherwise the next
        // hourly check tries again instead of the week's report being lost.
        var sent = await _telegramNotifier.SendMessageWithRetryAsync(message, cancellationToken: cancellationToken);
        if (!sent)
        {
            _logger.LogWarning("Haftalık özet gönderilemedi, bir sonraki kontrolde tekrar denenecek.");
            return;
        }
        _stateStore.SetLastWeeklyReportSent(DateTime.Now);
    }
}