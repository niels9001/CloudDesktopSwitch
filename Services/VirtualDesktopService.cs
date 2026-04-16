using System.Diagnostics;
using System.Runtime.InteropServices;
using CloudDesktopSwitch.Interop;

namespace CloudDesktopSwitch.Services;

/// <summary>
/// Wraps the undocumented Virtual Desktop COM interfaces into a clean C# API.
/// Handles COM initialization, service resolution, and provides high-level
/// operations for creating, removing, switching, and managing virtual desktops.
/// </summary>
internal sealed class VirtualDesktopService : IDisposable
{
    private IVirtualDesktopManagerInternal? _managerInternal;
    private IVirtualDesktopManager? _manager;
    private IApplicationViewCollection? _viewCollection;
    private bool _initialized;

    /// <summary>Prefix used to mark desktops we own, for safe cleanup.</summary>
    private const string OwnedDesktopPrefix = "☁ ";

    public bool IsInitialized => _initialized;

    /// <summary>
    /// Initialize COM interfaces. Must be called from an STA thread.
    /// Returns false if the COM interfaces are not available (wrong Windows version).
    /// </summary>
    public bool Initialize()
    {
        try
        {
            var shellType = Type.GetTypeFromCLSID(VirtualDesktopGuids.CLSID_ImmersiveShell)
                ?? throw new InvalidOperationException("ImmersiveShell CLSID not found");

            var shell = (IServiceProvider10)Activator.CreateInstance(shellType)!;

            var clsidInternal = VirtualDesktopGuids.CLSID_VirtualDesktopManagerInternal;
            var iidInternal = typeof(IVirtualDesktopManagerInternal).GUID;
            _managerInternal = (IVirtualDesktopManagerInternal)shell.QueryService(ref clsidInternal, ref iidInternal);

            var managerType = Type.GetTypeFromCLSID(VirtualDesktopGuids.CLSID_VirtualDesktopManager)
                ?? throw new InvalidOperationException("VirtualDesktopManager CLSID not found");
            _manager = (IVirtualDesktopManager)Activator.CreateInstance(managerType)!;

            var iidViewCollection = typeof(IApplicationViewCollection).GUID;
            _viewCollection = (IApplicationViewCollection)shell.QueryService(ref iidViewCollection, ref iidViewCollection);

            _initialized = true;
            Trace.WriteLine("[VirtualDesktopService] COM interfaces initialized successfully.");
            return true;
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"[VirtualDesktopService] Failed to initialize COM interfaces: {ex.Message}");
            Trace.WriteLine("[VirtualDesktopService] This may mean your Windows build is not supported.");
            _initialized = false;
            return false;
        }
    }

    private void EnsureInitialized()
    {
        if (!_initialized || _managerInternal is null || _manager is null)
            throw new InvalidOperationException("VirtualDesktopService not initialized. Call Initialize() first.");
    }

    // ============================================================
    // Desktop enumeration
    // ============================================================

    public int GetDesktopCount()
    {
        EnsureInitialized();
        return _managerInternal!.GetCount();
    }

    public Guid GetCurrentDesktopId()
    {
        EnsureInitialized();
        return _managerInternal!.GetCurrentDesktop().GetId();
    }

    public IVirtualDesktop GetCurrentDesktop()
    {
        EnsureInitialized();
        return _managerInternal!.GetCurrentDesktop();
    }

    public List<(Guid Id, string Name, int Index)> GetAllDesktops()
    {
        EnsureInitialized();
        var result = new List<(Guid, string, int)>();

        _managerInternal!.GetDesktops(out var desktops);
        desktops.GetCount(out int count);

        var iid = typeof(IVirtualDesktop).GUID;
        for (int i = 0; i < count; i++)
        {
            desktops.GetAt(i, ref iid, out var obj);
            var vd = (IVirtualDesktop)obj;
            result.Add((vd.GetId(), HStringHelper.Read(vd.GetName()), i));
        }
        Marshal.ReleaseComObject(desktops);

        return result;
    }

    public IVirtualDesktop? FindDesktopById(Guid desktopId)
    {
        EnsureInitialized();
        try
        {
            return _managerInternal!.FindDesktop(ref desktopId);
        }
        catch (COMException)
        {
            return null;
        }
    }

    // ============================================================
    // Desktop creation / removal
    // ============================================================

    /// <summary>
    /// Creates a new virtual desktop with our ownership prefix in its name.
    /// </summary>
    public (Guid Id, IVirtualDesktop Desktop) CreateDesktop(string cloudPcName)
    {
        EnsureInitialized();
        var desktop = _managerInternal!.CreateDesktop();
        var name = $"{OwnedDesktopPrefix}{cloudPcName}";

        try
        {
            var hName = HStringHelper.Create(name);
            try
            {
                _managerInternal.SetDesktopName(desktop, hName);
            }
            finally
            {
                HStringHelper.Delete(hName);
            }
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"[VirtualDesktopService] Failed to set desktop name: {ex.Message}");
        }

        var id = desktop.GetId();
        Trace.WriteLine($"[VirtualDesktopService] Created desktop '{name}' (ID: {id})");
        return (id, desktop);
    }

    /// <summary>
    /// Removes a virtual desktop, falling back to the first available desktop.
    /// Only removes desktops that have our ownership prefix.
    /// </summary>
    public bool RemoveDesktop(Guid desktopId)
    {
        EnsureInitialized();
        try
        {
            var desktop = _managerInternal!.FindDesktop(ref desktopId);
            var name = HStringHelper.Read(desktop.GetName());

            if (!name.StartsWith(OwnedDesktopPrefix))
            {
                Trace.WriteLine($"[VirtualDesktopService] Refusing to remove desktop '{name}' — not owned by us.");
                return false;
            }

            // Find a fallback desktop (first one that isn't the one we're removing)
            _managerInternal.GetDesktops(out var desktops);
            desktops.GetCount(out int count);

            IVirtualDesktop? fallback = null;
            var iid = typeof(IVirtualDesktop).GUID;
            for (int i = 0; i < count; i++)
            {
                desktops.GetAt(i, ref iid, out var obj);
                var vd = (IVirtualDesktop)obj;
                if (vd.GetId() != desktopId)
                {
                    fallback = vd;
                    break;
                }
            }
            Marshal.ReleaseComObject(desktops);

            if (fallback is null)
            {
                Trace.WriteLine("[VirtualDesktopService] Cannot remove last desktop.");
                return false;
            }

            _managerInternal.RemoveDesktop(desktop, fallback);
            Trace.WriteLine($"[VirtualDesktopService] Removed desktop '{name}' (ID: {desktopId})");
            return true;
        }
        catch (COMException ex)
        {
            Trace.WriteLine($"[VirtualDesktopService] Failed to remove desktop {desktopId}: {ex.Message}");
            return false;
        }
    }

    // ============================================================
    // Desktop switching
    // ============================================================

    public void SwitchToDesktop(Guid desktopId)
    {
        EnsureInitialized();
        var desktop = _managerInternal!.FindDesktop(ref desktopId);
        _managerInternal.SwitchDesktop(desktop);
    }

    public void SwitchToDesktop(IVirtualDesktop desktop)
    {
        EnsureInitialized();
        _managerInternal!.SwitchDesktop(desktop);
    }

    // ============================================================
    // Window-to-desktop management
    // ============================================================

    /// <summary>
    /// Moves a window to a specific virtual desktop.
    /// Tries the internal API first (works for packaged/UWP apps like Windows App),
    /// then falls back to the official API.
    /// </summary>
    public bool MoveWindowToDesktop(IntPtr hwnd, Guid desktopId)
    {
        EnsureInitialized();

        // Try internal API first — works for packaged apps like MSRDC
        try
        {
            if (_viewCollection is not null)
            {
                _viewCollection.GetViewForHwnd(hwnd, out var view);
                var desktop = _managerInternal!.FindDesktop(ref desktopId);
                _managerInternal.MoveViewToDesktop(view, desktop);
                Trace.WriteLine($"[VirtualDesktopService] Moved window 0x{hwnd:X} to desktop {desktopId} (via view)");
                return true;
            }
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"[VirtualDesktopService] Internal move failed: {ex.Message}, trying official API...");
        }

        // Fallback: official IVirtualDesktopManager API
        try
        {
            _manager!.MoveWindowToDesktop(hwnd, ref desktopId);
            Trace.WriteLine($"[VirtualDesktopService] Moved window 0x{hwnd:X} to desktop {desktopId} (via official API)");
            return true;
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"[VirtualDesktopService] Failed to move window: {ex.Message}");
            return false;
        }
    }

    public bool IsWindowOnCurrentDesktop(IntPtr hwnd)
    {
        EnsureInitialized();
        try
        {
            return _manager!.IsWindowOnCurrentVirtualDesktop(hwnd);
        }
        catch
        {
            return false;
        }
    }

    public Guid? GetWindowDesktopId(IntPtr hwnd)
    {
        EnsureInitialized();
        try
        {
            return _manager!.GetWindowDesktopId(hwnd);
        }
        catch
        {
            return null;
        }
    }

    // ============================================================
    // Cleanup
    // ============================================================

    /// <summary>
    /// Removes all virtual desktops that have our ownership prefix.
    /// Used for startup reconciliation and shutdown cleanup.
    /// </summary>
    public int CleanupOwnedDesktops()
    {
        if (!_initialized) return 0;

        int removed = 0;
        try
        {
            var desktops = GetAllDesktops();
            foreach (var (id, name, _) in desktops)
            {
                if (name.StartsWith(OwnedDesktopPrefix))
                {
                    if (RemoveDesktop(id))
                        removed++;
                }
            }
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"[VirtualDesktopService] Cleanup error: {ex.Message}");
        }

        if (removed > 0)
            Trace.WriteLine($"[VirtualDesktopService] Cleaned up {removed} orphaned desktop(s).");

        return removed;
    }

    public void Dispose()
    {
        if (_managerInternal is not null)
            Marshal.ReleaseComObject(_managerInternal);
        if (_manager is not null)
            Marshal.ReleaseComObject(_manager);
        if (_viewCollection is not null)
            Marshal.ReleaseComObject(_viewCollection);

        _managerInternal = null;
        _manager = null;
        _viewCollection = null;
        _initialized = false;
    }
}
