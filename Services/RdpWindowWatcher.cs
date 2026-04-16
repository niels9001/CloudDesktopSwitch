using System.Diagnostics;
using System.Runtime.InteropServices;
using CloudDesktopSwitch.Interop;
using CloudDesktopSwitch.Models;

namespace CloudDesktopSwitch.Services;

/// <summary>
/// Detects running Windows App (MSRDC) and mstsc.exe RDP windows.
/// Uses WinEvent hooks for real-time detection with a slow reconciliation poll as fallback.
/// </summary>
internal sealed class RdpWindowWatcher : IDisposable
{
    // Known RDP client process names (lowercase)
    private static readonly HashSet<string> RdpProcessNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "msrdc",       // Windows App (new Remote Desktop client)
        "ms-rd",       // Windows App alternate name
        "mstsc",       // Classic Remote Desktop
    };

    // Known RDP window class names
    private static readonly HashSet<string> RdpClassNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "TscShellContainerClass",  // mstsc.exe main window
        "OPContainerClass",        // mstsc.exe sub-window
    };

    private readonly Dictionary<string, RdpSessionInfo> _activeSessions = [];
    private readonly object _lock = new();
    private System.Threading.Timer? _reconcileTimer;
    private GCHandle _delegateHandle;
    private IntPtr _showHook;
    private IntPtr _destroyHook;
    private IntPtr _nameChangeHook;
    private bool _disposed;

    /// <summary>Fires when a new RDP session window is detected.</summary>
    public event EventHandler<RdpSessionInfo>? SessionDetected;

    /// <summary>Fires when an RDP session window is no longer found.</summary>
    public event EventHandler<RdpSessionInfo>? SessionLost;

    public IReadOnlyCollection<RdpSessionInfo> ActiveSessions
    {
        get { lock (_lock) return _activeSessions.Values.ToList(); }
    }

    public void Start()
    {
        // Do an initial full scan
        FullScan();

        // Set up WinEvent hooks for real-time detection
        User32.WinEventDelegate handler = OnWinEvent;
        _delegateHandle = GCHandle.Alloc(handler);

        _showHook = User32.SetWinEventHook(
            User32.EVENT_OBJECT_SHOW, User32.EVENT_OBJECT_SHOW,
            IntPtr.Zero, handler, 0, 0, User32.WINEVENT_OUTOFCONTEXT);

        _destroyHook = User32.SetWinEventHook(
            User32.EVENT_OBJECT_DESTROY, User32.EVENT_OBJECT_DESTROY,
            IntPtr.Zero, handler, 0, 0, User32.WINEVENT_OUTOFCONTEXT);

        _nameChangeHook = User32.SetWinEventHook(
            User32.EVENT_OBJECT_NAMECHANGE, User32.EVENT_OBJECT_NAMECHANGE,
            IntPtr.Zero, handler, 0, 0, User32.WINEVENT_OUTOFCONTEXT);

        // Slow reconciliation poll every 10 seconds to catch anything missed
        _reconcileTimer = new System.Threading.Timer(_ => FullScan(), null, 10_000, 10_000);

        Trace.WriteLine("[RdpWindowWatcher] Started with WinEvent hooks + reconciliation poll.");
    }

    private void OnWinEvent(
        IntPtr hWinEventHook, uint eventType,
        IntPtr hwnd, int idObject, int idChild,
        uint dwEventThread, uint dwmsEventTime)
    {
        if (hwnd == IntPtr.Zero || idObject != 0) return;

        switch (eventType)
        {
            case User32.EVENT_OBJECT_SHOW:
                TryAddWindow(hwnd);
                break;

            case User32.EVENT_OBJECT_DESTROY:
                TryRemoveWindow(hwnd);
                break;

            case User32.EVENT_OBJECT_NAMECHANGE:
                TryUpdateWindow(hwnd);
                break;
        }
    }

    private bool IsRdpWindow(IntPtr hwnd, out uint processId, out string processName)
    {
        processId = 0;
        processName = string.Empty;

        if (!User32.IsWindowVisible(hwnd))
            return false;

        User32.GetWindowThreadProcessId(hwnd, out processId);
        if (processId == 0) return false;

        try
        {
            using var process = Process.GetProcessById((int)processId);
            processName = process.ProcessName;

            if (!RdpProcessNames.Contains(processName))
                return false;
        }
        catch
        {
            return false;
        }

        // For MSRDC (Windows App), the main session window has a meaningful title
        var title = User32.GetWindowText(hwnd);
        if (string.IsNullOrWhiteSpace(title))
            return false;

        // Filter out utility windows (settings, about dialogs, etc.)
        // RDP session windows typically show the machine name or "Remote Desktop"
        var className = User32.GetClassName(hwnd);

        // For mstsc.exe, check class name
        if (processName.Equals("mstsc", StringComparison.OrdinalIgnoreCase))
        {
            if (!RdpClassNames.Contains(className))
                return false;
        }

        return true;
    }

    private void TryAddWindow(IntPtr hwnd)
    {
        if (!IsRdpWindow(hwnd, out var pid, out var processName))
            return;

        var title = User32.GetWindowText(hwnd);
        var key = $"{pid}:{hwnd}";

        lock (_lock)
        {
            if (_activeSessions.ContainsKey(key))
                return;

            var session = new RdpSessionInfo
            {
                Hwnd = hwnd,
                ProcessId = pid,
                WindowTitle = title,
                DisplayName = ExtractDisplayName(title, processName),
                ProcessName = processName
            };

            _activeSessions[key] = session;
            Trace.WriteLine($"[RdpWindowWatcher] New session: {session}");
            SessionDetected?.Invoke(this, session);
        }
    }

    private void TryRemoveWindow(IntPtr hwnd)
    {
        lock (_lock)
        {
            var key = _activeSessions.Keys.FirstOrDefault(k => k.EndsWith($":{hwnd}"));
            if (key is null) return;

            var session = _activeSessions[key];
            _activeSessions.Remove(key);
            Trace.WriteLine($"[RdpWindowWatcher] Lost session: {session}");
            SessionLost?.Invoke(this, session);
        }
    }

    private void TryUpdateWindow(IntPtr hwnd)
    {
        lock (_lock)
        {
            var key = _activeSessions.Keys.FirstOrDefault(k => k.EndsWith($":{hwnd}"));
            if (key is null)
            {
                // New window we didn't know about — try to add
                TryAddWindow(hwnd);
                return;
            }

            var session = _activeSessions[key];
            var newTitle = User32.GetWindowText(hwnd);
            if (newTitle != session.WindowTitle)
            {
                session.WindowTitle = newTitle;
                session.DisplayName = ExtractDisplayName(newTitle, session.ProcessName);
                Trace.WriteLine($"[RdpWindowWatcher] Session updated: {session}");
            }
        }
    }

    /// <summary>
    /// Full scan of all windows — used for initial detection and periodic reconciliation.
    /// </summary>
    /// <summary>
    /// Triggers an immediate full scan for RDP windows.
    /// </summary>
    public void Refresh() => FullScan();

    private void FullScan()
    {
        var found = new Dictionary<string, (IntPtr hwnd, uint pid, string title, string processName)>();

        User32.EnumWindows((hwnd, _) =>
        {
            if (IsRdpWindow(hwnd, out var pid, out var processName))
            {
                var title = User32.GetWindowText(hwnd);
                var key = $"{pid}:{hwnd}";
                found[key] = (hwnd, pid, title, processName);
            }
            return true;
        }, IntPtr.Zero);

        lock (_lock)
        {
            // Detect new sessions
            foreach (var (key, info) in found)
            {
                if (!_activeSessions.ContainsKey(key))
                {
                    var session = new RdpSessionInfo
                    {
                        Hwnd = info.hwnd,
                        ProcessId = info.pid,
                        WindowTitle = info.title,
                        DisplayName = ExtractDisplayName(info.title, info.processName),
                        ProcessName = info.processName
                    };
                    _activeSessions[key] = session;
                    Trace.WriteLine($"[RdpWindowWatcher] Reconcile found new session: {session}");
                    SessionDetected?.Invoke(this, session);
                }
            }

            // Detect lost sessions
            var lostKeys = _activeSessions.Keys.Except(found.Keys).ToList();
            foreach (var key in lostKeys)
            {
                var session = _activeSessions[key];

                // Double-check: is the window truly gone?
                if (!User32.IsWindowVisible(session.Hwnd))
                {
                    _activeSessions.Remove(key);
                    Trace.WriteLine($"[RdpWindowWatcher] Reconcile removed session: {session}");
                    SessionLost?.Invoke(this, session);
                }
            }
        }
    }

    /// <summary>
    /// Extracts a friendly display name from the RDP window title.
    /// E.g., "CloudPC - Remote Desktop" → "CloudPC"
    /// </summary>
    private static string ExtractDisplayName(string windowTitle, string processName)
    {
        if (string.IsNullOrWhiteSpace(windowTitle))
            return "Remote Desktop";

        // Windows App format: "MachineName - Remote Desktop" or just machine name
        var dashIndex = windowTitle.IndexOf(" - ", StringComparison.Ordinal);
        if (dashIndex > 0)
            return windowTitle[..dashIndex].Trim();

        // mstsc format: "MachineName - Remote Desktop Connection"
        dashIndex = windowTitle.IndexOf(" - Remote Desktop", StringComparison.OrdinalIgnoreCase);
        if (dashIndex > 0)
            return windowTitle[..dashIndex].Trim();

        return windowTitle.Trim();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _reconcileTimer?.Dispose();

        if (_showHook != IntPtr.Zero) User32.UnhookWinEvent(_showHook);
        if (_destroyHook != IntPtr.Zero) User32.UnhookWinEvent(_destroyHook);
        if (_nameChangeHook != IntPtr.Zero) User32.UnhookWinEvent(_nameChangeHook);

        if (_delegateHandle.IsAllocated) _delegateHandle.Free();
    }
}
