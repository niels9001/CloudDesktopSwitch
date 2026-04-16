using System.Diagnostics;
using CloudDesktopSwitch.Interop;

namespace CloudDesktopSwitch.Services;

/// <summary>
/// Manages window state: sets windows to borderless fullscreen and restores them.
/// </summary>
internal static class WindowManager
{
    /// <summary>
    /// Makes a window borderless fullscreen on its current monitor.
    /// Returns the original window style for later restoration.
    /// </summary>
    public static (nint OriginalStyle, nint OriginalExStyle) SetFullscreen(IntPtr hwnd)
    {
        var originalStyle = User32.GetWindowLongPtrW(hwnd, User32.GWL_STYLE);
        var originalExStyle = User32.GetWindowLongPtrW(hwnd, User32.GWL_EXSTYLE);

        // Remove borders, title bar, and resize frame
        var newStyle = originalStyle
            & ~(nint)User32.WS_CAPTION
            & ~(nint)User32.WS_THICKFRAME
            & ~(nint)User32.WS_BORDER;

        User32.SetWindowLongPtrW(hwnd, User32.GWL_STYLE, newStyle);

        // Get the monitor this window is on
        var monitor = User32.MonitorFromWindow(hwnd, User32.MONITOR_DEFAULTTONEAREST);
        var monitorInfo = new User32.MONITORINFO { cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<User32.MONITORINFO>() };
        User32.GetMonitorInfoW(monitor, ref monitorInfo);

        // Resize to fill the entire monitor
        var rc = monitorInfo.rcMonitor;
        User32.SetWindowPos(
            hwnd, User32.HWND_TOP,
            rc.Left, rc.Top,
            rc.Right - rc.Left, rc.Bottom - rc.Top,
            User32.SWP_FRAMECHANGED | User32.SWP_SHOWWINDOW);

        Trace.WriteLine($"[WindowManager] Set window 0x{hwnd:X} to fullscreen ({rc.Right - rc.Left}x{rc.Bottom - rc.Top})");

        return (originalStyle, originalExStyle);
    }

    /// <summary>
    /// Restores a window to its original style.
    /// </summary>
    public static void RestoreWindow(IntPtr hwnd, nint originalStyle, nint originalExStyle)
    {
        User32.SetWindowLongPtrW(hwnd, User32.GWL_STYLE, originalStyle);
        User32.SetWindowLongPtrW(hwnd, User32.GWL_EXSTYLE, originalExStyle);

        // Apply style changes and let Windows reposition
        User32.SetWindowPos(
            hwnd, IntPtr.Zero,
            0, 0, 0, 0,
            User32.SWP_NOMOVE | User32.SWP_NOSIZE | User32.SWP_NOZORDER | User32.SWP_FRAMECHANGED);

        User32.ShowWindow(hwnd, User32.SW_RESTORE);

        Trace.WriteLine($"[WindowManager] Restored window 0x{hwnd:X} to original style");
    }

    /// <summary>
    /// Checks if a window is still alive and visible.
    /// </summary>
    public static bool IsWindowAlive(IntPtr hwnd)
    {
        return hwnd != IntPtr.Zero && User32.IsWindowVisible(hwnd);
    }

    /// <summary>
    /// Brings a window to the foreground.
    /// </summary>
    public static void BringToFront(IntPtr hwnd)
    {
        User32.ShowWindow(hwnd, User32.SW_RESTORE);
        User32.SetForegroundWindow(hwnd);
    }
}
