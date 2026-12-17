using Telegram.Bot;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;

namespace PcUptimeTelegramTracker.Worker.Services;

// Answers on-demand report commands sent to the bot, via long polling
// (getUpdates) — no public endpoint/webhook needed. Only messages from the
// configured ChatId are answered, so nobody else who finds the bot can read
// the PC's usage data.
public class BotCommandService : BackgroundService
{
    // Must stay below TelegramNotifier's HttpClient timeout (45s).
    private const int LongPollTimeoutSeconds = 30;
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(5);

    // Telegram command names must be lowercase latin letters/digits/underscore.
    private static readonly BotCommand[] Commands =
    {
        new("simdi", "Şu anki oturum"),
        new("bugun", "Bugünün özeti"),
        new("hafta", "Son 7 günün özeti"),
        new("yardim", "Komut listesi")
    };

    private readonly TelegramNotifier _notifier;
    private readonly ReportBuilder _reportBuilder;
    private readonly ILogger<BotCommandService> _logger;

    public BotCommandService(TelegramNotifier notifier, ReportBuilder reportBuilder, ILogger<BotCommandService> logger)
    {
        _notifier = notifier;
        _reportBuilder = reportBuilder;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var client = _notifier.Client;
        int? offset = null;
        var initialized = false;

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                // Done inside the loop so it's retried if the network isn't up
                // yet at boot.
                if (!initialized)
                {
                    await client.SetMyCommands(Commands, cancellationToken: stoppingToken);
                    offset = await SkipPendingUpdatesAsync(client, stoppingToken);
                    initialized = true;
                    _logger.LogInformation("Bot komut dinleme başladı.");
                }

                var updates = await client.GetUpdates(
                    offset, limit: 100, timeout: LongPollTimeoutSeconds,
                    allowedUpdates: new[] { UpdateType.Message }, cancellationToken: stoppingToken);

                foreach (var update in updates)
                {
                    offset = update.Id + 1;
                    await HandleUpdateAsync(update, stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                // Network drop, resume from sleep/Fast Startup mid-request, or a
                // 409 if another instance (e.g. a debug run) is polling too.
                _logger.LogWarning(ex, "Bot komutları alınamadı, {Delay} sonra tekrar denenecek.", RetryDelay);
                try
                {
                    await Task.Delay(RetryDelay, stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }
    }

    // Commands sent while the PC was off would be answered with data from a
    // different moment than the user asked about, so drop them on startup.
    private static async Task<int?> SkipPendingUpdatesAsync(ITelegramBotClient client, CancellationToken cancellationToken)
    {
        var pending = await client.GetUpdates(offset: -1, limit: 1, timeout: 0, cancellationToken: cancellationToken);
        return pending.Length > 0 ? pending[^1].Id + 1 : null;
    }

    private async Task HandleUpdateAsync(Update update, CancellationToken cancellationToken)
    {
        var message = update.Message;
        if (message?.Text is not { } text || !text.StartsWith('/')) return;

        if (message.Chat.Id.ToString() != _notifier.ChatId)
        {
            _logger.LogWarning("Yetkisiz sohbetten komut yok sayıldı.");
            return;
        }

        // "/simdi@MyBot extra args" → "simdi"
        var command = text.Split(' ', 2)[0].TrimStart('/').Split('@')[0].ToLowerInvariant();

        string reply;
        try
        {
            reply = command switch
            {
                "simdi" or "şimdi" => _reportBuilder.BuildCurrentSessionMessage(),
                "bugun" or "bugün" => BuildToday(),
                "hafta" => BuildWeek(),
                _ => HelpText()
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Komut raporu oluşturulamadı: {Command}", command);
            reply = "⚠️ Rapor oluşturulamadı.";
        }

        await _notifier.SendMessageAsync(reply, cancellationToken);
    }

    private string BuildToday()
    {
        var header = $"📊 Bugünün Özeti\n🗓️ {DateTime.Today:dd.MM.yyyy}";
        return _reportBuilder.BuildPeriodSummary(header, DateTime.Today, includeCurrentSession: true, includeDailyBreakdown: false)
               ?? "Bugün için veri yok.";
    }

    private string BuildWeek()
    {
        var from = DateTime.Today.AddDays(-6);
        var header = $"📈 Son 7 Gün\n🗓️ {from:dd.MM.yyyy} → {DateTime.Today:dd.MM.yyyy}";
        return _reportBuilder.BuildPeriodSummary(header, from, includeCurrentSession: true, includeDailyBreakdown: true)
               ?? "Son 7 gün için veri yok.";
    }

    private static string HelpText() =>
        "🤖 Komutlar:\n" + string.Join("\n", Commands.Select(c => $"/{c.Command} — {c.Description}"));
}
