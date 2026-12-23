# Display Preset Manager — v1.0.20 Beta

A free, open-source Windows utility for creating and switching **brightness,
contrast and gamma** presets with global hotkeys, including during compatible
games. DPM uses the Windows gamma ramp API rather than RivaTuner or
GPU-vendor-specific settings. It can import existing RivaTuner 2.24 color
schemes and their associated hotkeys.

**SDR only (HDR not supported).** DPM does not adjust displays known to be
in HDR or Advanced Color mode.

DPM adjusts software color curves, not monitor backlight or physical monitor
controls. It does not access game processes, inject code, use overlays or
shaders, install drivers, require administrator elevation, collect telemetry
or make network requests.

![Display Preset Manager main window in dark mode](Screenshots/MainWindow.webp)

## Important — no warranty, no guaranteed support

Display Preset Manager is a free, independent hobby project. Copyright (C)
2026 Display Preset Manager contributors. It is licensed under the GNU
General Public License, version 3 only (GPL-3.0-only); see LICENSE.txt for the
complete license, including its warranty disclaimer and limitation of liability.

**Use at your own risk. No warranty. No guaranteed support.**

- The software is supplied as-is, without any guarantee of functionality,
  reliability, compatibility, fitness for a particular purpose, uninterrupted
  operation, restoration of settings, or acceptance by any game or service.
- To the fullest extent permitted by applicable law, the contributors disclaim
  liability for harm or loss arising from the use or inability to use DPM,
  including display or configuration issues, lost data, interruption, or
  account restrictions. The full license governs; mandatory legal rights
  remain unaffected.
- There is no commitment to provide technical support, troubleshooting, bug
  fixes, updates, security patches, responses to reports or continued
  development. Any assistance, investigation and future releases are entirely
  voluntary and at the contributors' discretion.
- Read the limitations and recovery procedure, back up your presets, and
  verify compatibility with your hardware, Windows display mode and any
  applicable game rules before use. Do not use DPM where it is prohibited.
- GPLv3 permits redistribution, including paid redistribution, subject to its
  terms. When sharing an executable, comply with the license's corresponding
  source and notice requirements. This project makes no promises concerning
  third-party builds or modified versions.

## Features

- Create, duplicate, rename, reorder and delete custom presets.
- Apply saved presets instantly, or adjust sliders with a live preview and
  automatic 15-second revert if changes are not confirmed.
- Protected **Original** preset to restore the captured display settings.
- Global hotkeys for each preset and Original, with a separate optional
  shortcut to enable or disable all preset hotkeys.
- Follow the primary display or target a specific compatible monitor by its
  Windows monitor identity rather than its logical DISPLAY number.
- Per-monitor recovery records for restoring original settings after an
  interrupted session.
- Import and export presets as JSON; import supported RivaTuner 2.24
  schemes from the installed registry or a registry backup.
- System tray controls, optional Start with Windows, and light, dark or
  Windows-following appearance.
- Local configuration, backups and diagnostic logs.

## Building DPM

There is no prebuilt release. DPM is built locally from the source in this
repository. The build uses the C# compiler (`csc.exe`) that ships with
Windows .NET Framework 4.x, from `%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319`
(or `Framework` if the 64-bit compiler is absent). It needs no SDK, Visual
Studio or package download, does not download tools and does not launch the
resulting executable.

1. Use Windows 10 or Windows 11 with .NET Framework 4.8.
2. Get the source with `git clone` or by downloading the repository.
3. Double-click `Build.cmd`, or run it from a Command Prompt in the
   repository folder.
4. On success it prints `Build successful` and creates
   `DisplayPresetManager.exe` in the repository folder. If the compiler is not
   found or the build fails, it prints the reason and waits for a key press.
5. Optionally, run the self-test with DPM closed:

   ```cmd
   DisplayPresetManager.exe --self-test
   ```

   The self-test checks calculations, configuration handling, parsers and
   assembly metadata. It does not change display settings, startup
   registration or saved configuration.

Notes:

- The EXE is unsigned and is excluded from git by `.gitignore`. Rebuild after
  pulling changes.
- Unsigned, locally built executables can trigger antivirus heuristics. See
  [Beta testing and security](#beta-testing-and-security) and review any
  detection rather than disabling protection.
- To rebuild, close any running copy of DPM first so that the EXE is not
  locked.

## Requirements and running DPM

- Windows 10 or Windows 11 with .NET Framework 4.8.
- An SDR display and graphics driver that support Windows gamma ramp
  adjustments. Compatibility depends on the display, driver and application.
- Close RivaTuner and other color-adjustment utilities before use if they
  would compete for control of the same gamma ramp.

[Build DPM](#building-dpm), then launch `DisplayPresetManager.exe`. Move the
EXE to a permanent folder first if you plan to use **Start with Windows**.

## Quick start

1. Confirm that your intended display is in SDR mode. DPM excludes known
   HDR/Advanced Color and ambiguous or mirrored displays. When color mode
   is unknown, only explicitly confirm the display after checking SDR.
2. Launch DPM. Original is captured for compatible displays; nothing is
   applied automatically.
3. Click **New** to create a preset and choose its target display.
4. Adjust the sliders. **Keep & save** confirms and persists the changes.
   **Revert**, or 15 seconds of inactivity during a preview, restores the
   preceding display state. Use **Apply preset** to apply saved values.
5. Click **Hotkeys** to assign a shortcut to the selected preset and,
   optionally, to toggle all preset hotkeys. No shortcuts are assigned
   by default. You can also assign a shortcut to Original.
6. Minimize to the system tray to use the shortcuts while DPM is running.
   Turn **All preset hotkeys** off to release preset shortcuts; the
   optional toggle shortcut remains available. Tray and button actions
   remain available even when preset hotkeys are off.
7. Select **Original** to restore captured settings, or use **Exit** to
   close DPM and attempt to restore every display it changed.

### Adjustment ranges

| Adjustment | Range |
| --- | --- |
| Brightness | Approximately -49% to +49% |
| Contrast | -82% to +82% |
| Gamma | 0.50 to 6.00 |

Original represents the actual ramp captured when DPM starts, not a
guarantee that the display was previously factory-calibrated. All presets
share the same visual slider scales. Native brightness uses whole percentage
points, while imported RivaTuner brightness retains its exact legacy steps
(up to +/-49.02%). Native and imported presets use their respective
calculation orders.

Begin with moderate adjustments. Extreme combinations may be rejected by
DPM's tonal-range checks or by the graphics driver. DPM reports detected
failures and attempts restoration.

## Importing RivaTuner 2.24 presets

Open the settings gear, select **RivaTuner**, and choose:

- **Import from installed registry** to read the installed RivaTuner data.
- **Import from registry backup** to read an exported Regedit `.reg` file.
  A legacy registry backup is read as data; DPM does not execute or apply it.

To include linked hotkeys in an exported backup, export the entire
`HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Unwinder\RivaTuner` branch
(or the equivalent 32-bit registry path). The Color branch contains the
schemes; Launcher contains links and shortcuts. A Launcher-only backup
does not contain color schemes.

Select the schemes to import, use the original names or generate value-based
names, and optionally select **Import linked hotkeys** (off by default).
The importer:

- Supports the observed 56-byte classic all-channel color scheme format.
  Unsupported formats and RGB-specific curves are not guessed.
- Groups identical same-name schemes saved under multiple logical display
  numbers. Different same-name variants remain separate.
- Requires valid unique preset names. Imported presets follow the primary
  display by default.
- Matches Launcher shortcuts by scheme name rather than DISPLAY number.
  Unsupported, reserved, ambiguous and conflicting shortcuts remain
  unassigned; review any warnings before confirming.
- Does not overwrite existing presets or shortcuts, apply imported presets
  automatically, or modify RivaTuner registry data.

The conversion is based on observed RivaTuner 2.24 data and calibration
samples. Exact visual matching on all hardware is not guaranteed.

## Hotkeys and startup

The hotkey editor supports keyboard capture and key selection, detects
duplicates and checks Windows registration. Reserved combinations are
blocked, and common typing/editing shortcuts or AltGr-sensitive combinations
require confirmation. A preset duplicate does not inherit its hotkey.
Original cannot be renamed, moved, modified or deleted.

**Start with Windows** is optional and disabled by default. It registers
DPM for the current user, using the Run registry key, and starts it minimized
to the tray. Safety or recovery dialogs may still appear. It never
automatically applies a custom preset. If you move the executable, disable
startup, save, then enable and save again from the new location to update
the registered path.

The close button minimizes to the tray by default. Use **Exit** from the
main window or tray menu to end the application.

## Display targeting and saved settings

A preset can follow the primary display or target a specific monitor using
a hash of its Windows monitor interface path, rather than DISPLAY1/2.
Only uniquely identifiable compatible displays captured at startup are
adjusted. Restart DPM after adding a monitor. Reconnected monitors must
match their original identities.

Different monitors can have different presets active. Display changes cancel
active previews; DPM does not automatically reapply presets when a game,
resolution or display mode changes. **Last applied** identifies the last
successful action, not a guarantee of the current image.

Settings are stored separately from the executable:

```text
%LOCALAPPDATA%\DisplayPresetManager\settings.json
%LOCALAPPDATA%\DisplayPresetManager\settings.backup.json
%LOCALAPPDATA%\DisplayPresetManager\Recovery\<monitor-id>.txt
%LOCALAPPDATA%\DisplayPresetManager\Logs\DisplayPresetManager.log
%LOCALAPPDATA%\DisplayPresetManager\Logs\DisplayPresetManager-previous.log
```

DPM validates saved settings and keeps a backup of the preceding valid file.
If settings are damaged, it offers recovery from a valid backup or defaults,
preserving the damaged file after confirmation.

Use the settings gear to export/import JSON presets, open the configuration
and log folders, or export the diagnostic log. Import merges presets without
overwriting existing entries; conflicting shortcuts may be omitted and
monitor targets may need to be reassigned. Imported presets are not
automatically applied. Use the GUI rather than editing internal fields.
Recovery records must not be edited manually.

Logs are stored locally and rotate at approximately 1 MB, retaining one
previous log. Review exported diagnostics before sharing, since they can
contain preset names, monitor descriptions and local paths.

## Recovery and limitations

Before writing to a display, DPM records the exact original gamma ramp.
It checks the target monitor identity, color mode and curve, and reads back
the result. Failed adjustments trigger an attempted restoration. Recovery
records are removed only after successful restoration and verification.

If DPM is force-closed or crashes with a custom preset active, the changed
settings may remain applied. Reconnect the matching SDR monitor, relaunch
DPM and approve restoration when prompted. If all records are successfully
restored and verified, DPM starts normally with freshly captured baselines.
Declining recovery or leaving unresolved records prevents a new session.

The preview timeout is not an independent watchdog and cannot restore a
display while an operating-system or driver call is blocked. If necessary,
use Windows or GPU-vendor color controls to restore normal appearance,
or sign out or restart. Preserve recovery records until correct settings
are confirmed. Never restore a recovery record to a different display.

Windows or a graphics driver can reject or reset gamma ramps; other software
may override them. Successful API readback does not guarantee that the
monitor image or a game actually changed. HDR is unsupported, and display
mode detection is not infallible.

No blanket GPU, game or anti-cheat compatibility is claimed. Verify
applicable game rules before using DPM.

## Beta testing and security

This is the initial public beta version. Development testing on a Windows
system with an AMD RX 9070 XT and one SDR monitor covered preset management,
global hotkeys (including in-game), RivaTuner import, persistence, preview,
restoration, recovery, tray controls, Windows startup and 125/150/200% DPI
scaling. The v1.0.20 build was also reported to launch normally, with working
title bar, controls, preset application, hotkeys, Original and Exit. The included
self-test also returned PASS on the tester's locally compiled v1.0.20 EXE.

These are project tester reports, not an independent security audit or
comprehensive compatibility certification. Multi-monitor, mixed SDR/HDR,
other graphics hardware and additional game configurations remain unverified.

The assembly requests the Windows system directory for its direct native API
imports to reduce DLL search-order hijacking risk. This is not a general
guarantee against DLL-loading attacks.

An online scan of a locally built v1.0.20 executable reported 3/69 vendor
detections at the time of review. These detections have not been independently
resolved. See the [VirusTotal report for that specific executable](https://www.virustotal.com/gui/file/70268d86a5965777d23226de62a1bec36592d82d80080a398c2b41aceb24335c).
Scan results can change and apply only to the exact file scanned. Do not
disable security controls or assume that a clean scan guarantees safety.

See [validation notes](Source/Testing/Validation.txt) for the test status
and remaining checks.

## Repository contents

The repository includes:

- `Build.cmd` — local Windows build script.
- `Source/` — C# source and application manifest.
- `Source/Assets/` — application icon and PNG artwork.
- `Screenshots/` — application screenshots.
- `Source/Testing/Validation.txt` — validation status and regression checklist.
- `LICENSE.txt` — complete GPLv3 license.

## References

- [Windows gamma ramp API](https://learn.microsoft.com/windows/win32/api/wingdi/nf-wingdi-setdevicegammaramp)
- [Windows global hotkeys](https://learn.microsoft.com/windows/win32/api/winuser/nf-winuser-registerhotkey)
- [Windows display information](https://learn.microsoft.com/windows/win32/api/wingdi/ne-wingdi-displayconfig_device_info_type)
- [Native DLL import search paths](https://learn.microsoft.com/en-us/dotnet/fundamentals/code-analysis/quality-rules/ca5392)
- [License — GPL-3.0-only](LICENSE.txt)
