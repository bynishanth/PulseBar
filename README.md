# PulseBar

> Ultra-lightweight, transparent desktop system monitor overlay for Windows 10/11 built with **C# (.NET 8)**, **native WinForms/Win32 GDI+**, and **DWM Acrylic blur-behind**.

No Electron, no WebView2, no background bloat. Designed to run continuously from boot to shutdown on laptops and desktops with near-zero overhead.

---

## Highlights

- **Minimal Footprint:** Hardware sensor handles initialized once at startup; UI repaints only when displayed values change; polling pauses automatically when Windows is locked (`SessionSwitch`).
- **Laptop-Safe Telemetry:** Powered by `LibreHardwareMonitorLib` (signed **PawnIO** driver) with automatic native Win32 fallbacks (`GlobalMemoryStatusEx`, `GetSystemPowerStatus`, `GetIfTable2`, `GetSystemTimes`, `CallNtPowerInformation`) so it never crashes even without extra drivers.
- **dGPU Sleep Protection:** Skips polling discrete NVIDIA/AMD GPUs when unplugged on battery so Optimus/switchable graphics stay asleep.
- **Battery-Aware Polling:** Defaults to `2000ms` on AC and automatically slows to `4000ms` on battery.
- **Two Switchable Layouts:**
  - **Horizontal Pill:** Ultra-thin bar ideal for pinning to the top edge of your screen.
  - **Vertical Card:** Compact stack ideal for a screen corner.
- **Smart Thermal Color Coding:** Indicator dot and text shift subtly by temperature (`<70Â°C` white/cyan, `70â€“84Â°C` amber, `>=85Â°C` coral red).
- **Hover-to-Peek Details:** Hover `>600ms` when unlocked to expand NVMe SSD temperature and the Top 3 RAM/CPU-consuming processes.
- **Stealth & Ghost Mode:** Hidden from Taskbar & Alt+Tab (`WS_EX_TOOLWINDOW`), snaps to screen edges, validates multi-monitor bounds, and supports `WS_EX_TRANSPARENT` click-through mode.
- **Zero-UAC Boot Persistence:** Uses Windows Task Scheduler (`ONLOGON` with highest privileges) via the tray menu. 100% offline, zero telemetry.

---

## Shortcuts & Controls

| Action | Shortcut / Control |
| :--- | :--- |
| **Lock Position & Click-Through (Ghost Mode)** | `Ctrl + Shift + L` |
| **Show / Hide Overlay** | `Ctrl + Shift + H` |
| **Quick Show / Hide** | Double-click System Tray icon |
| **Move & Edge Snap** | Left-click drag (when unlocked) |
| **Settings & Toggles** | Right-click System Tray icon |
| **Remove Startup Task** | `PulseBar.exe --uninstall-startup` |

---

## One-Time PawnIO Driver Setup (Optional, for CPU Temps)

`LibreHardwareMonitorLib` v0.9.6+ uses the signed **PawnIO** driver instead of legacy WinRing0. To enable CPU package temperature and per-core clocks:

```powershell
winget install namazso.PawnIO
```

*(If PawnIO is not installed, PulseBar continues running normally using native Windows APIs for CPU %, RAM, Network, and Battery.)*

---

## Build & Publish

### Prerequisites
- Windows 10 / 11 (x64)
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)

### Build
```powershell
dotnet build PulseBar.sln -c Release -p:Platform=x64
```

### Publish Single-File Self-Contained Executable
```powershell
.\build.ps1
```
Output is written to `publish\PulseBar.exe`. User configuration is stored locally at `%AppData%\PulseBar\config.json`.

---

## Project Structure

```text
â”œâ”€â”€ PulseBar.sln
â”œâ”€â”€ build.ps1                      # Single-file self-contained publisher
â””â”€â”€ PulseBar/
    â”œâ”€â”€ Program.cs                 # Single-instance Mutex & app entrypoint
    â”œâ”€â”€ app.manifest               # PerMonitorV2 DPI & asInvoker manifest
    â”œâ”€â”€ Models/
    â”‚   â”œâ”€â”€ AppConfig.cs           # JSON source-generated config model
    â”‚   â””â”€â”€ TelemetrySnapshot.cs   # Display-equality struct for zero-waste repaints
    â”œâ”€â”€ Sensors/
    â”‚   â”œâ”€â”€ HardwareTelemetryService.cs  # LibreHardwareMonitorLib + dGPU sleep guard
    â”‚   â””â”€â”€ NativeTelemetryFallback.cs   # Win32 fallbacks & on-demand process sampler
    â”œâ”€â”€ Services/
    â”‚   â”œâ”€â”€ ConfigService.cs       # %AppData%\PulseBar\config.json persistence
    â”‚   â”œâ”€â”€ HotkeyService.cs       # Global RegisterHotKey manager
    â”‚   â”œâ”€â”€ StartupTaskService.cs  # Windows Task Scheduler ONLOGON persistence
    â”‚   â””â”€â”€ Win32Interop.cs        # DWM Acrylic, rounded corners, click-through, trimming
    â””â”€â”€ UI/
        â”œâ”€â”€ HudForm.cs             # Double-buffered GDI+ transparent HUD
        â””â”€â”€ TrayController.cs      # System tray icon & context menu
```

---

## License
[MIT](LICENSE)
