using System.Diagnostics;

namespace CloudDesktopSwitch.Services;

/// <summary>
/// Monitors for virtual desktop switches by polling the current desktop ID.
/// Uses a fast poll interval (~150ms) for responsive detection.
/// </summary>
internal sealed class DesktopSwitchMonitor : IDisposable
{
    private readonly VirtualDesktopService _vdService;
    private System.Threading.Timer? _timer;
    private Guid _lastDesktopId;
    private bool _disposed;

    /// <summary>Fires when the user switches to a different virtual desktop.</summary>
    public event EventHandler<DesktopSwitchedEventArgs>? DesktopSwitched;

    public Guid CurrentDesktopId => _lastDesktopId;

    public DesktopSwitchMonitor(VirtualDesktopService vdService)
    {
        _vdService = vdService;
    }

    public void Start(int pollIntervalMs = 150)
    {
        try
        {
            _lastDesktopId = _vdService.GetCurrentDesktopId();
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"[DesktopSwitchMonitor] Failed to get initial desktop ID: {ex.Message}");
            _lastDesktopId = Guid.Empty;
        }

        _timer = new System.Threading.Timer(PollDesktop, null, pollIntervalMs, pollIntervalMs);
        Trace.WriteLine($"[DesktopSwitchMonitor] Started polling (interval: {pollIntervalMs}ms)");
    }

    private void PollDesktop(object? state)
    {
        if (_disposed) return;

        try
        {
            var currentId = _vdService.GetCurrentDesktopId();

            if (currentId != _lastDesktopId)
            {
                var oldId = _lastDesktopId;
                _lastDesktopId = currentId;

                Trace.WriteLine($"[DesktopSwitchMonitor] Desktop switched: {oldId} → {currentId}");
                DesktopSwitched?.Invoke(this, new DesktopSwitchedEventArgs(oldId, currentId));
            }
        }
        catch (Exception ex)
        {
            Trace.TraceError($"[DesktopSwitchMonitor] Poll error: {ex.Message}");
        }
    }

    public void Stop()
    {
        _timer?.Change(Timeout.Infinite, Timeout.Infinite);
        Trace.WriteLine("[DesktopSwitchMonitor] Stopped.");
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _timer?.Dispose();
    }
}

internal sealed class DesktopSwitchedEventArgs : EventArgs
{
    public Guid OldDesktopId { get; }
    public Guid NewDesktopId { get; }

    public DesktopSwitchedEventArgs(Guid oldId, Guid newId)
    {
        OldDesktopId = oldId;
        NewDesktopId = newId;
    }
}
