using System.Diagnostics;
using CloudDesktopSwitch;

// Route trace output to console for debugging
Trace.Listeners.Add(new ConsoleTraceListener());

// Prevent multiple instances
using var mutex = new Mutex(true, "CloudDesktopSwitch-SingleInstance", out bool isNew);
if (!isNew)
{
    MessageBox.Show(
        "CloudDesktopSwitch is already running.\nCheck the system tray.",
        "CloudDesktopSwitch",
        MessageBoxButtons.OK,
        MessageBoxIcon.Information);
    return;
}

Application.EnableVisualStyles();
Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
Application.SetCompatibleTextRenderingDefault(false);
Application.Run(new App());

