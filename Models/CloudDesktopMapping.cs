namespace CloudDesktopSwitch.Models;

/// <summary>
/// Represents a tracked mapping between an RDP window and a virtual desktop.
/// </summary>
internal sealed class CloudDesktopMapping
{
    public required RdpSessionInfo Session { get; init; }

    /// <summary>GUID of the virtual desktop we created for this session.</summary>
    public Guid VirtualDesktopId { get; set; }

    /// <summary>Original window style before we modified it (for cleanup/restore).</summary>
    public nint OriginalStyle { get; set; }

    /// <summary>Original window extended style.</summary>
    public nint OriginalExStyle { get; set; }

    /// <summary>Whether we created the virtual desktop (vs. reused an existing one).</summary>
    public bool OwnsDesktop { get; set; }

    /// <summary>When this mapping was created.</summary>
    public DateTime CreatedAt { get; init; } = DateTime.UtcNow;
}
