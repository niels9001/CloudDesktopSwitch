using System.Diagnostics;
using CloudDesktopSwitch.Models;

namespace CloudDesktopSwitch.Services;

/// <summary>
/// The brain of CloudDesktopSwitch. Ties together RDP window detection,
/// virtual desktop management, and window positioning to make Cloud PCs
/// feel like native virtual desktops.
/// </summary>
internal sealed class CloudDesktopOrchestrator : IDisposable
{
    private readonly VirtualDesktopService _vdService;
    private readonly RdpWindowWatcher _watcher;
    private readonly DesktopSwitchMonitor _switchMonitor;

    // Active mappings: session key → mapping
    private readonly Dictionary<string, CloudDesktopMapping> _mappings = [];
    private readonly object _lock = new();
    private bool _enabled = true;
    private bool _disposed;

    public event EventHandler<string>? StatusChanged;
    public event EventHandler<CloudDesktopMapping>? MappingAdded;
    public event EventHandler<CloudDesktopMapping>? MappingRemoved;

    public bool IsEnabled
    {
        get => _enabled;
        set
        {
            _enabled = value;
            StatusChanged?.Invoke(this, _enabled ? "Enabled" : "Disabled");
        }
    }

    public IReadOnlyList<CloudDesktopMapping> ActiveMappings
    {
        get { lock (_lock) return _mappings.Values.ToList(); }
    }

    public CloudDesktopOrchestrator(
        VirtualDesktopService vdService,
        RdpWindowWatcher watcher,
        DesktopSwitchMonitor switchMonitor)
    {
        _vdService = vdService;
        _watcher = watcher;
        _switchMonitor = switchMonitor;
    }

    /// <summary>
    /// Start orchestration: listen for RDP sessions and manage virtual desktops.
    /// </summary>
    public void Start()
    {
        // Clean up any orphaned desktops from previous runs
        _vdService.CleanupOwnedDesktops();

        // Wire up events
        _watcher.SessionDetected += OnSessionDetected;
        _watcher.SessionLost += OnSessionLost;
        _switchMonitor.DesktopSwitched += OnDesktopSwitched;

        // Start the watchers
        _watcher.Start();
        _switchMonitor.Start();

        StatusChanged?.Invoke(this, "Running");
        Trace.WriteLine("[Orchestrator] Started.");
    }

    private void OnSessionDetected(object? sender, RdpSessionInfo session)
    {
        if (!_enabled) return;

        lock (_lock)
        {
            if (_mappings.ContainsKey(session.Key))
                return;

            try
            {
                // 1. Create a virtual desktop for this Cloud PC
                var (desktopId, _) = _vdService.CreateDesktop(session.DisplayName);

                // 2. Move the RDP window to that desktop
                _vdService.MoveWindowToDesktop(session.Hwnd, desktopId);

                // 3. Set the RDP window to fullscreen
                var (origStyle, origExStyle) = WindowManager.SetFullscreen(session.Hwnd);

                // 4. Record the mapping
                var mapping = new CloudDesktopMapping
                {
                    Session = session,
                    VirtualDesktopId = desktopId,
                    OriginalStyle = origStyle,
                    OriginalExStyle = origExStyle,
                    OwnsDesktop = true
                };

                _mappings[session.Key] = mapping;
                MappingAdded?.Invoke(this, mapping);

                Trace.WriteLine($"[Orchestrator] Mapped '{session.DisplayName}' → Desktop {desktopId}");
                StatusChanged?.Invoke(this, $"Added: {session.DisplayName}");
            }
            catch (Exception ex)
            {
                Trace.TraceError($"[Orchestrator] Failed to map session '{session.DisplayName}': {ex.Message}");
            }
        }
    }

    private void OnSessionLost(object? sender, RdpSessionInfo session)
    {
        lock (_lock)
        {
            if (!_mappings.TryGetValue(session.Key, out var mapping))
                return;

            try
            {
                // If user is currently on this desktop, switch away first
                var currentDesktop = _vdService.GetCurrentDesktopId();
                if (currentDesktop == mapping.VirtualDesktopId)
                {
                    // Switch to the first non-owned desktop
                    var allDesktops = _vdService.GetAllDesktops();
                    var fallback = allDesktops.FirstOrDefault(d => d.Id != mapping.VirtualDesktopId);
                    if (fallback.Id != Guid.Empty)
                    {
                        _vdService.SwitchToDesktop(fallback.Id);
                    }
                }

                // Restore window style (in case the window still exists but is disconnecting)
                if (WindowManager.IsWindowAlive(session.Hwnd))
                {
                    WindowManager.RestoreWindow(session.Hwnd, mapping.OriginalStyle, mapping.OriginalExStyle);
                }

                // Remove the virtual desktop
                if (mapping.OwnsDesktop)
                {
                    _vdService.RemoveDesktop(mapping.VirtualDesktopId);
                }

                _mappings.Remove(session.Key);
                MappingRemoved?.Invoke(this, mapping);

                Trace.WriteLine($"[Orchestrator] Unmapped '{session.DisplayName}'");
                StatusChanged?.Invoke(this, $"Removed: {session.DisplayName}");
            }
            catch (Exception ex)
            {
                Trace.TraceError($"[Orchestrator] Failed to unmap session '{session.DisplayName}': {ex.Message}");
                _mappings.Remove(session.Key);
            }
        }
    }

    private void OnDesktopSwitched(object? sender, DesktopSwitchedEventArgs e)
    {
        if (!_enabled) return;

        lock (_lock)
        {
            // If the user switched TO a cloud desktop, ensure the RDP window is focused
            var cloudMapping = _mappings.Values.FirstOrDefault(m => m.VirtualDesktopId == e.NewDesktopId);
            if (cloudMapping is not null && WindowManager.IsWindowAlive(cloudMapping.Session.Hwnd))
            {
                WindowManager.BringToFront(cloudMapping.Session.Hwnd);
                Trace.WriteLine($"[Orchestrator] Focused '{cloudMapping.Session.DisplayName}' on desktop switch");
            }
        }
    }

    /// <summary>
    /// Gracefully shut down: restore all windows and remove owned desktops.
    /// </summary>
    public void Shutdown()
    {
        Trace.WriteLine("[Orchestrator] Shutting down...");

        _watcher.SessionDetected -= OnSessionDetected;
        _watcher.SessionLost -= OnSessionLost;
        _switchMonitor.DesktopSwitched -= OnDesktopSwitched;

        lock (_lock)
        {
            // Switch to a non-owned desktop first
            var allDesktops = _vdService.GetAllDesktops();
            var safeDesktop = allDesktops.FirstOrDefault(d =>
                !_mappings.Values.Any(m => m.VirtualDesktopId == d.Id));
            if (safeDesktop.Id != Guid.Empty)
            {
                try { _vdService.SwitchToDesktop(safeDesktop.Id); } catch { }
            }

            foreach (var mapping in _mappings.Values.ToList())
            {
                try
                {
                    // Restore RDP window style
                    if (WindowManager.IsWindowAlive(mapping.Session.Hwnd))
                    {
                        // Move window back to the first desktop before restoring
                        if (safeDesktop.Id != Guid.Empty)
                            _vdService.MoveWindowToDesktop(mapping.Session.Hwnd, safeDesktop.Id);

                        WindowManager.RestoreWindow(mapping.Session.Hwnd, mapping.OriginalStyle, mapping.OriginalExStyle);
                    }

                    // Remove owned desktop
                    if (mapping.OwnsDesktop)
                        _vdService.RemoveDesktop(mapping.VirtualDesktopId);
                }
                catch (Exception ex)
                {
                    Trace.TraceError($"[Orchestrator] Shutdown cleanup error: {ex.Message}");
                }
            }

            _mappings.Clear();
        }

        StatusChanged?.Invoke(this, "Stopped");
        Trace.WriteLine("[Orchestrator] Shutdown complete.");
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Shutdown();
    }
}
