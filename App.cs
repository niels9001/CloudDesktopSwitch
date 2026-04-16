using System.Diagnostics;
using System.Drawing;
using CloudDesktopSwitch.Services;

namespace CloudDesktopSwitch;

/// <summary>
/// System tray application that runs the CloudDesktopSwitch orchestrator.
/// </summary>
internal sealed class App : ApplicationContext
{
    private readonly NotifyIcon _trayIcon;
    private readonly VirtualDesktopService _vdService;
    private readonly RdpWindowWatcher _watcher;
    private readonly DesktopSwitchMonitor _switchMonitor;
    private readonly CloudDesktopOrchestrator _orchestrator;
    private readonly ContextMenuStrip _contextMenu;
    private readonly ToolStripMenuItem _statusItem;
    private readonly ToolStripMenuItem _mappingsItem;
    private readonly ToolStripMenuItem _enableItem;

    public App()
    {
        // Initialize services
        _vdService = new VirtualDesktopService();
        _watcher = new RdpWindowWatcher();
        _switchMonitor = new DesktopSwitchMonitor(_vdService);
        _orchestrator = new CloudDesktopOrchestrator(_vdService, _watcher, _switchMonitor);

        // Build context menu
        _statusItem = new ToolStripMenuItem("Initializing...") { Enabled = false };
        _mappingsItem = new ToolStripMenuItem("Cloud Desktops") { Enabled = false };
        _enableItem = new ToolStripMenuItem("Enabled", null, OnToggleEnabled) { Checked = true };

        _contextMenu = new ContextMenuStrip();
        _contextMenu.Items.Add(_statusItem);
        _contextMenu.Items.Add(new ToolStripSeparator());
        _contextMenu.Items.Add(_mappingsItem);
        _contextMenu.Items.Add(new ToolStripSeparator());
        _contextMenu.Items.Add(_enableItem);
        _contextMenu.Items.Add(new ToolStripMenuItem("🔄 Refresh", null, OnRefresh));
        _contextMenu.Items.Add(new ToolStripSeparator());
        _contextMenu.Items.Add(new ToolStripMenuItem("Exit", null, OnExit));

        _contextMenu.Opening += OnMenuOpening;

        // Create tray icon
        _trayIcon = new NotifyIcon
        {
            Icon = CreateCloudIcon(),
            Text = "CloudDesktopSwitch",
            ContextMenuStrip = _contextMenu,
            Visible = true
        };

        _trayIcon.DoubleClick += (_, _) => ShowStatus();

        // Wire up status updates
        _orchestrator.StatusChanged += (_, status) =>
        {
            _statusItem.Text = $"Status: {status}";
            _trayIcon.Text = $"CloudDesktopSwitch — {status}";
        };

        _orchestrator.MappingAdded += (_, mapping) =>
        {
            _trayIcon.ShowBalloonTip(
                2000,
                "Cloud Desktop Added",
                $"☁ {mapping.Session.DisplayName} is now a virtual desktop.",
                ToolTipIcon.Info);
        };

        // Start
        Initialize();
    }

    private void Initialize()
    {
        if (!_vdService.Initialize())
        {
            _statusItem.Text = "Error: COM init failed";
            _trayIcon.ShowBalloonTip(
                5000,
                "CloudDesktopSwitch",
                "Failed to initialize Virtual Desktop APIs. Your Windows version may not be supported.",
                ToolTipIcon.Error);
            return;
        }

        try
        {
            _orchestrator.Start();
        }
        catch (Exception ex)
        {
            _statusItem.Text = $"Error: {ex.Message}";
            Trace.TraceError($"[App] Failed to start orchestrator: {ex}");
        }
    }

    private void OnMenuOpening(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        // Refresh the mappings submenu
        _mappingsItem.DropDownItems.Clear();

        var mappings = _orchestrator.ActiveMappings;
        if (mappings.Count == 0)
        {
            _mappingsItem.Text = "Cloud Desktops (none)";
            _mappingsItem.Enabled = false;
        }
        else
        {
            _mappingsItem.Text = $"Cloud Desktops ({mappings.Count})";
            _mappingsItem.Enabled = true;

            foreach (var mapping in mappings)
            {
                var item = new ToolStripMenuItem($"☁ {mapping.Session.DisplayName}")
                {
                    ToolTipText = $"PID: {mapping.Session.ProcessId}\nDesktop: {mapping.VirtualDesktopId:N}"
                };
                _mappingsItem.DropDownItems.Add(item);
            }
        }
    }

    private void OnToggleEnabled(object? sender, EventArgs e)
    {
        _enableItem.Checked = !_enableItem.Checked;
        _orchestrator.IsEnabled = _enableItem.Checked;
    }

    private void OnRefresh(object? sender, EventArgs e)
    {
        _watcher.Refresh();
        var sessions = _watcher.ActiveSessions;
        var msg = sessions.Count == 0
            ? "No RDP sessions found."
            : $"Found {sessions.Count} session(s):\n{string.Join("\n", sessions.Select(s => $"  {s.ProcessName}: \"{s.WindowTitle}\""))}";
        _trayIcon.ShowBalloonTip(3000, "CloudDesktopSwitch", msg, ToolTipIcon.Info);
    }

    private void OnExit(object? sender, EventArgs e)
    {
        _orchestrator.Shutdown();
        _trayIcon.Visible = false;
        _trayIcon.Dispose();
        _vdService.Dispose();
        _watcher.Dispose();
        _switchMonitor.Dispose();
        Application.Exit();
    }

    private void ShowStatus()
    {
        var mappings = _orchestrator.ActiveMappings;
        var msg = mappings.Count == 0
            ? "No Cloud PCs connected.\n\nOpen Windows App and connect to a Cloud PC — it will automatically appear as a virtual desktop."
            : $"Active Cloud Desktops:\n\n{string.Join("\n", mappings.Select(m => $"  ☁ {m.Session.DisplayName}"))}";

        MessageBox.Show(msg, "CloudDesktopSwitch", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    /// <summary>
    /// Creates a simple cloud icon for the system tray.
    /// </summary>
    private static Icon CreateCloudIcon()
    {
        var bmp = new Bitmap(16, 16);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);

        // Simple cloud shape
        using var brush = new SolidBrush(Color.FromArgb(0, 120, 212)); // Windows blue
        g.FillEllipse(brush, 2, 6, 8, 8);    // Left body
        g.FillEllipse(brush, 6, 6, 8, 8);    // Right body
        g.FillEllipse(brush, 3, 3, 7, 7);    // Top bump left
        g.FillEllipse(brush, 7, 2, 6, 6);    // Top bump right

        return Icon.FromHandle(bmp.GetHicon());
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _orchestrator.Dispose();
            _switchMonitor.Dispose();
            _watcher.Dispose();
            _vdService.Dispose();
            _trayIcon.Dispose();
            _contextMenu.Dispose();
        }
        base.Dispose(disposing);
    }
}
