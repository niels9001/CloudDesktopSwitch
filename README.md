# ☁ CloudDesktopSwitch

Make your Cloud PC feel like a native virtual desktop. Swipe between desktops and seamlessly transition between your local machine and your Cloud PC.

## How it works

```
Desktop 1 (Local)  ←→  Desktop 2 (Local)  ←→  ☁ Cloud PC
      ← Win+Ctrl+Arrow or touchpad swipe →
```

1. **Start CloudDesktopSwitch** — runs in the system tray
2. **Connect to a Cloud PC** via Windows App (MSRDC)
3. **CloudDesktopSwitch auto-detects** the RDP window
4. **Creates a virtual desktop** named "☁ [Cloud PC Name]"
5. **Moves the RDP window** there in fullscreen
6. **Swipe right** → you're on your Cloud PC
7. **Swipe left** → you're back on your local desktop
8. **Disconnect** → virtual desktop is cleaned up

## Requirements

- Windows 11 (22H2 or later, tested on 24H2)
- .NET 8 Runtime
- Windows App (MSRDC) or mstsc.exe for RDP connections

## Build & Run

```bash
dotnet build
dotnet run
```

Or build a standalone executable:

```bash
dotnet publish -c Release -r win-x64 --self-contained
```

## Architecture

```
┌─────────────────────────────────────────────────┐
│              CloudDesktopSwitch                  │
│                                                  │
│  RdpWindowWatcher ─── detects MSRDC windows      │
│  VirtualDesktopService ─── COM interop for VDs   │
│  DesktopSwitchMonitor ─── detects VD switches    │
│  WindowManager ─── fullscreen management         │
│  CloudDesktopOrchestrator ─── ties it all        │
│  System Tray ─── status & control                │
└─────────────────────────────────────────────────┘
```

## How it detects RDP windows

Uses **WinEvent hooks** (real-time) + **reconciliation poll** (every 10s) to detect:
- `msrdc.exe` — Windows App (new Remote Desktop client)
- `mstsc.exe` — Classic Remote Desktop Connection

## Known limitations

- **Undocumented COM APIs**: Uses internal Windows Virtual Desktop interfaces (GUIDs for Win11 24H2). May break with future Windows updates.
- **Keyboard shortcuts**: When the RDP window is focused, `Win+Ctrl+Arrow` may be captured by the remote session. Configure Windows App to use keyboard shortcuts locally ("Apply Windows key combinations: On this computer").
- **Single monitor**: Currently positions the fullscreen window on the primary monitor.

## Tips

- In **Windows App settings** → set "Use keyboard shortcuts" to **"Only when not in full screen"** to ensure desktop-switching shortcuts work locally.
- Double-click the tray icon to see active Cloud Desktop mappings.
- Right-click the tray icon to enable/disable or exit.

## License

MIT
