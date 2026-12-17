using PcUptimeTelegramTracker.Worker.Models;
using PcUptimeTelegramTracker.Worker.Services;
using PcUptimeTelegramTracker.Worker.Storage;
public class Worker : BackgroundService
{
    // Longer than the 7-day report window, so a weekly report delayed by the
    // PC being off for a few days still finds the start of its week.
    private static readonly TimeSpan DataRetention = TimeSpan.FromDays(14);

    private readonly ILogger<Worker> _logger;
    private readonly TelegramNotifier _telegramNotifier;
    private readonly UptimeTrackerService _uptimeTracker;
    private readonly SessionStateStore _sessionStateStore;
    private readonly ProcessUsageCollector _processUsageCollector;
    private readonly UsageRepository _usageRepository;
    private readonly WeeklyReportService _weeklyReportService;
    private readonly ReportBuilder _reportBuilder;
    private readonly PresenceTracker _presenceTracker;

    public Worker(
        ILogger<Worker> logger,
        TelegramNotifier telegramNotifier,
        UptimeTrackerService uptimeTracker,
        SessionStateStore sessionStateStore,
        ProcessUsageCollector processUsageCollector,
        UsageRepository usageRepository,
        WeeklyReportService weeklyReportService,
        ReportBuilder reportBuilder,
        PresenceTracker presenceTracker)
    {
        _reportBuilder = reportBuilder;
        _presenceTracker = presenceTracker;
        _logger = logger;
        _telegramNotifier = telegramNotifier;
        _uptimeTracker = uptimeTracker;
        _sessionStateStore = sessionStateStore;
        _processUsageCollector = processUsageCollector;
        _usageRepository = usageRepository;
        _weeklyReportService = weeklyReportService;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            _logger.LogInformation("PcUptimeTelegramTracker başlatıldı.");

            _uptimeTracker.LoadTodaysHistory();
            _uptimeTracker.StartLiveWatching();
            _usageRepository.PruneOlderThan(DateTime.Now - DataRetention);
            _presenceTracker.RecordInitialState(_uptimeTracker.GetCurrentSessionStartTime());

            await ReportPreviousSessionIfNeeded(stoppingToken);
            await _weeklyReportService.SendIfDueAsync(stoppingToken);

            var currentSessionStart = _uptimeTracker.GetCurrentSessionStartTime();

            // Fast Startup can resume this exact process across a shutdown/startup
            // cycle instead of restarting it — so we also react to a live boot
            // detection, not just to the one-time startup logic above.
            _uptimeTracker.BootDetected += async (timestamp) =>
            {
                try
                {
                    _logger.LogInformation("Canlı açılış tespit edildi (muhtemelen Hızlı Başlatma sonrası devam eden süreç).");
                    await ReportPreviousSessionIfNeeded(stoppingToken);
                    currentSessionStart = timestamp;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Canlı açılış sonrası oturum raporlama hatası.");
                }
            };

            var minuteCounter = 0;
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(60));
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                _processUsageCollector.SampleOnce(currentSessionStart);

                minuteCounter++;
                if (minuteCounter >= 60)
                {
                    minuteCounter = 0;
                    await _weeklyReportService.SendIfDueAsync(stoppingToken);

                    // Not only at startup: with Fast Startup this process can
                    // keep running for weeks without restarting.
                    _usageRepository.PruneOlderThan(DateTime.Now - DataRetention);
                }
            }
        }
        catch (OperationCanceledException)
        {
            _logger.LogInformation("Servis normal şekilde durduruluyor.");
        }
        catch (Exception ex)
        {
            _logger.LogCritical(ex, "Servis beklenmedik bir hata nedeniyle çöktü.");
            throw;
        }
    }

    private async Task ReportPreviousSessionIfNeeded(CancellationToken cancellationToken)
    {
        var session = _uptimeTracker.DetermineLastCompletedSession();
        if (session is null) return;

        var lastReported = _sessionStateStore.GetLastReportedSessionEnd();
        if (lastReported.HasValue && session.EndTime <= lastReported.Value)
        {
            return;
        }

        session.PresentDuration = _presenceTracker.ComputePresent(session.StartTime, session.EndTime, session.AwakeIntervals);

        _usageRepository.SaveSession(
            session.StartTime, session.EndTime, session.AwakeDuration, session.SleepDuration, session.EndedCleanly,
            session.PresentDuration);

        var message = _reportBuilder.BuildPreviousSessionMessage(session);

        var sent = await _telegramNotifier.SendMessageWithRetryAsync(message, cancellationToken: cancellationToken);
        if (sent)
        {
            _sessionStateStore.SetLastReportedSessionEnd(session.EndTime);
        }
    }
}