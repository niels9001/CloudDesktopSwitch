using System.Diagnostics;
using CloudDesktopSwitch;

// Route trace output to a log file for debugging
var logPath = Path.Combine(AppContext.BaseDirectory, "clouddesktopswitch.log");
Trace.Listeners.Add(new TextWriterTraceListener(logPath) { TraceOutputOptions = TraceOptions.DateTime });
Trace.AutoFlush = true;
Trace.WriteLine($"=== CloudDesktopSwitch started at {DateTime.Now} ===");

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

