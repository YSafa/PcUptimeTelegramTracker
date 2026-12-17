using System.ServiceProcess;
using Microsoft.Extensions.Hosting.WindowsServices;
using Microsoft.Extensions.Options;

namespace PcUptimeTelegramTracker.Worker.Services;

// The default Windows service lifetime, plus session-change notifications
// (lock/unlock/logon/logoff). The SCM only delivers these to services that
// opt in via CanHandleSessionChangeEvent, which must be set before start.
public sealed class PresenceAwareServiceLifetime : WindowsServiceLifetime
{
    private readonly PresenceTracker _presenceTracker;

    public PresenceAwareServiceLifetime(
        IHostEnvironment environment,
        IHostApplicationLifetime applicationLifetime,
        ILoggerFactory loggerFactory,
        IOptions<HostOptions> optionsAccessor,
        IOptions<WindowsServiceLifetimeOptions> windowsServiceOptionsAccessor,
        PresenceTracker presenceTracker)
        : base(environment, applicationLifetime, loggerFactory, optionsAccessor, windowsServiceOptionsAccessor)
    {
        _presenceTracker = presenceTracker;
        CanHandleSessionChangeEvent = true;
    }

    protected override void OnSessionChange(SessionChangeDescription changeDescription)
    {
        _presenceTracker.OnSessionChange(changeDescription.Reason);
        base.OnSessionChange(changeDescription);
    }
}
