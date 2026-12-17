using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.WindowsServices;
using PcUptimeTelegramTracker.Worker.Models;
using PcUptimeTelegramTracker.Worker.Services;
using PcUptimeTelegramTracker.Worker.Storage;

var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddSingleton<UptimeTrackerService>();
builder.Services.AddSingleton<SessionStateStore>();
builder.Services.AddSingleton<ProcessUsageCollector>();
builder.Services.AddSingleton<UsageRepository>();
builder.Services.AddSingleton<ProcessUsageCollector>();
builder.Services.AddSingleton<WeeklyReportService>();
builder.Services.AddSingleton<ReportBuilder>();

// appsettings.Local.json overrides values in appsettings.json.
// This file is in .gitignore, so it never gets committed — only exists locally.
builder.Configuration.AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: true);

builder.Services.Configure<TelegramSettings>(builder.Configuration.GetSection("Telegram"));
builder.Services.Configure<AppFilterSettings>(builder.Configuration.GetSection("AppFilter"));
builder.Services.AddSingleton<TelegramNotifier>();

// Required for proper integration with the Windows Service Control Manager
// when running as a service (under the SYSTEM account).
builder.Services.AddWindowsService(options =>
{
    options.ServiceName = "PcUptimeTelegramTracker";
});

// Replace the default service lifetime with one that also receives
// lock/unlock/logon/logoff notifications. Only when actually running as a
// service — a console/debug run has no SCM to deliver them.
builder.Services.AddSingleton<PresenceTracker>();
if (WindowsServiceHelpers.IsWindowsService())
{
    builder.Services.AddSingleton<IHostLifetime, PresenceAwareServiceLifetime>();
}

builder.Logging.AddEventLog(settings =>
{
    settings.SourceName = "PcUptimeTelegramTracker";
});

// Currently registers an empty Worker; EventLogWatcher, TelegramNotifier etc.
// will be added here later via AddSingleton/AddHostedService.
builder.Services.AddHostedService<Worker>();
builder.Services.AddHostedService<BotCommandService>();

var host = builder.Build();
host.Run();