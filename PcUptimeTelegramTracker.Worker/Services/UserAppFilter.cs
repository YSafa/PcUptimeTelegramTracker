using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace PcUptimeTelegramTracker.Worker.Services;

// Decides whether a process is a "user app" worth listing in reports.
//
// Ideally we'd keep only processes that own a visible window, but this
// service runs in session 0 and cannot see the user's desktop windows.
// So we approximate:
//  - session 0 processes are services (svchost, vgc, Defender...) → excluded;
//  - executables under the Windows folder are OS components
//    (explorer, dwm, RuntimeBroker, sihost...) → excluded.
// Results are cached per PID since a process's session/path never change.
public class UserAppFilter
{
    private const uint ProcessQueryLimitedInformation = 0x1000;

    private static readonly string WindowsDirectory =
        Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd('\\') + "\\";

    private Dictionary<int, bool> _cache = new();
    private Dictionary<int, bool> _nextCache = new();

    // Call once per sampling round, before IsUserApp calls for that round.
    public void BeginRound()
    {
        _nextCache = new Dictionary<int, bool>();
    }

    // Call once per sampling round, after it; drops PIDs that have exited.
    public void EndRound()
    {
        _cache = _nextCache;
    }

    public bool IsUserApp(Process process)
    {
        if (!_cache.TryGetValue(process.Id, out var result))
        {
            result = Classify(process);
        }
        _nextCache[process.Id] = result;
        return result;
    }

    private static bool Classify(Process process)
    {
        if (process.SessionId == 0) return false;

        var path = TryGetImagePath(process.Id);

        // Path unreadable even as SYSTEM: almost always a protected OS process
        // (csrss, winlogon...) — exclude rather than risk listing it.
        if (path is null) return false;

        return !path.StartsWith(WindowsDirectory, StringComparison.OrdinalIgnoreCase);
    }

    // QueryFullProcessImageName only needs limited query rights, so unlike
    // Process.MainModule it also works for protected processes (e.g. games
    // with anti-cheat) and doesn't load the whole module list.
    private static string? TryGetImagePath(int pid)
    {
        var handle = OpenProcess(ProcessQueryLimitedInformation, false, pid);
        if (handle == IntPtr.Zero) return null;

        try
        {
            var buffer = new StringBuilder(1024);
            var size = buffer.Capacity;
            return QueryFullProcessImageName(handle, 0, buffer, ref size) ? buffer.ToString(0, size) : null;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint desiredAccess, bool inheritHandle, int processId);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder exeName, ref int size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);
}
