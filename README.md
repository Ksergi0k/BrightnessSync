# BrightnessSync 2.0

A Windows tray app that synchronizes monitor brightness. Requires 64-bit Windows and .NET Framework 4.8. The app runs from a single executable.

## Controls

Click the sun in the system tray to open the panel. It uses the Windows app theme at launch. Each display has its own slider. BrightnessSync reads display names from EDID when available and falls back to device IDs.

- **All displays** sets the source brightness and adjusts the other displays using their calibration curves.
- Move an individual slider for manual adjustments. Move **All displays** or change the source brightness in Windows to resume automatic sync.
- **Pause sync** keeps automatic adjustments off until you choose **Resume sync**. The master control still works while paused.
- Scroll over the tray icon for 5% steps. Pin the icon to the visible tray area if needed. To disable scrolling, open **Settings**.
- In **Settings**, enable **Start with Windows** or choose global shortcuts. Shortcuts are off by default. Choose Ctrl+Alt, Ctrl+Shift or Alt+Shift with the Up and Down arrows for 5% steps.
- Right-click the icon for **Display brightness**, pause or resume, and **Exit**.

The first active WMI display sorted by device ID is the brightness source, usually the laptop panel. Without a WMI source, the master slider applies the same percentage to all available monitors and shows the first available reading. Calibration requires a WMI source.

BrightnessSync listens for WMI brightness events, display changes and wake events. It rechecks the source periodically and polls more often if event registration fails. A full scan runs about every 30 seconds in the background or every 4 seconds with the panel open.

## Calibration

1. Set the source and monitor sliders to levels that look equally bright.
2. Click **Add point** on the monitor. BrightnessSync reads both levels after pending adjustments finish and saves the pair immediately. The panel shows the saved percentages.
3. Repeat at any source level. Points are sorted automatically. Recording the same source level again replaces its previous value.

New profiles start with 0% → 0% and 100% → 100%. Display brightness can stay the same or rise as source brightness increases. A conflicting point leaves the profile unchanged. Click **…** beside **Add point** to edit values, click **Delete** beside a point to remove it (keep at least two) or choose **Reset** to restore the default curve. Click **Save** to apply those edits.

BrightnessSync interpolates between adjacent points and holds the nearest limit outside the calibrated range. Existing two-point profiles still work. For example, 10% → 5% and 90% → 65% map a 50% source level to 35% on the monitor.

Profiles are saved per pair of Windows device IDs in %LOCALAPPDATA%\BrightnessSync\levels-*.txt. Changing ports may require recalibration. The original EDO4179 and XMI34B1 pair uses the legacy levels.txt until you save a new profile.

## Troubleshooting

Enable DDC/CI in your monitor's on-screen menu. Some displays, docks and adapters do not support brightness commands (VCP 0x10). Try Extend mode if Windows cannot distinguish monitors in Duplicate mode.

To check detected displays without changing brightness, run these commands from the app folder in PowerShell.

    Start-Process .\BrightnessSync.exe -ArgumentList '--check' -Wait
    Get-Content .\check.txt -Encoding UTF8

## Build and test

Exit the previous version from the system tray. Run these commands in PowerShell from the project folder.

    .\test.ps1
    .\build.ps1
    .\BrightnessSync.exe

Tests use simulated displays and do not write hardware brightness or calibration profiles. Keep the executable in a stable location if you enable **Start with Windows**. The startup option uses the current user's BrightnessSync.lnk shortcut. Shortcut and wheel preferences are stored under HKCU\Software\BrightnessSync.
