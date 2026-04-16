namespace CloudDesktopSwitch.Models;

/// <summary>
/// Information about a detected RDP session window.
/// </summary>
internal sealed class RdpSessionInfo
{
    /// <summary>Window handle of the RDP session.</summary>
    public IntPtr Hwnd { get; init; }

    /// <summary>Process ID of the RDP client.</summary>
    public uint ProcessId { get; init; }

    /// <summary>Display name extracted from the window title (e.g. Cloud PC name).</summary>
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>The raw window title.</summary>
    public string WindowTitle { get; set; } = string.Empty;

    /// <summary>Process name (e.g. "msrdc", "mstsc").</summary>
    public string ProcessName { get; set; } = string.Empty;

    /// <summary>When this session was first detected.</summary>
    public DateTime DetectedAt { get; init; } = DateTime.UtcNow;

    /// <summary>Stable identity key for tracking across title changes.</summary>
    public string Key => $"{ProcessId}:{Hwnd}";

    public override string ToString() => $"{DisplayName} (PID:{ProcessId}, HWND:0x{Hwnd:X})";
}
