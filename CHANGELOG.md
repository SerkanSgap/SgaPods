# Changelog

All notable changes to **SgaPods** will be documented in this file.

## [1.2.0] - 2026-12-06

### Fixed
- **Tray Menu Disposal Crash (`InvalidOperationException`):** Fixed modifying `DropDownItems` while disposing old microphone menu entries when state refreshes while the tray menu is open.

### Added
- **Single-Instance Wake:** Launching a second `SgaPods.exe` instance now signals the running instance via a named `EventWaitHandle` and brings up the interactive battery flyout instead of exiting silently.
- **Tray Hands-Free Shortcut & Multi-Device Quick Switcher:** Toggle Windows Hands-Free Telephony and switch between paired/recent Apple accessories directly from the system tray menu.
- **Estimated Remaining Battery Time:** Computes an adaptive playback duration estimate (`~Xh Ym`) from rolling 10%-step discharge timing in the popup subtitle.
- **1-Click Verified In-App Updater & Background Check:** Optional 24-hour background update check plus 1-click installer download verified against GitHub Release `SHA256SUMS.txt`.
- **Real UI Screenshots & WinGet Manifests:** Added crisp dark-mode flyout/settings screenshots to `README.md` and WinGet 1.6.0 manifests under `winget/`.

## [1.1.0] - 2026-12-06

### Added
- **1-Click Windows Hands-Free Telephony Kill Switch:** Disable or re-enable Windows' Bluetooth Hands-Free Telephony (HFP/HSP) service directly from Settings -> Audio & Battery using documented Win32 `BluetoothApis.dll` APIs with on-demand UAC elevation (`--set-handsfree`). Locks AirPods into pure A2DP Stereo without navigating legacy Control Panel dialogs.

## [1.0.1] - 2026-12-06

### Changed
- **Zero-Prerequisite Packaging:** Added a self-contained Windows Setup installer (`SgaPods-Setup-win-x64.exe`) and standalone single-file portable executable (`SgaPods-Portable-win-x64.exe`) requiring no separate .NET installation.
- **GitHub Page Polish:** Rewrote `README.md` with clear download options, quick 3-step setup instructions, plain-English feature overview, supported device list, and FAQ.

## [1.0.0] - 2026-12-06

### Added
- **Driverless Apple Continuity BLE Companion:** Real-time left, right, and charging case battery tracking, charging indicators, and non-intrusive lid-open popups.
- **Studio Product Renders & Windows 11 Mica UI:** Transparent 3D product renders (`airpods_pro.png`, `airpods_stem.png`, `airpods_max.png`), custom application icon, Windows 11 Mica Settings window backdrop, and full Dark/Light Fluent control templates.
- **Zero-Friction Auto-Bind:** Automatically detects and binds paired Apple accessories in Windows Bluetooth settings.
- **Language-Independent HFP Audio Guard:** Uses CoreAudio `IDeviceTopology` hardware filter matching and live `IMMNotificationClient` notifications to automatically keep a PC microphone active and protect A2DP Stereo audio.
- **Windows Battery Saver Engine:**
  - Passive BLE scanning (`BluetoothLEScanningMode.Passive`) to avoid continuous `SCAN_REQ` wakeups.
  - Optional Stereo-Only connect mode disconnecting the HFP radio when an external microphone is used.
  - Configurable idle auto-disconnect with optional fallback audio output switching.
  - `IAudioMeterInformation` phantom wake-lock session detector for silent background apps.
- **Smart Ear Detection & Crowded-Room Hysteresis:** Configurable Mac-style any-ear vs. both-ears pause modes, single-bud-in-case support, debounce tuning, and 5-sample rolling RSSI hysteresis.
- **Interactive Flyout & Global Hotkeys:** Quick volume/mute controls, expandable Output/Mic drawer, fullscreen DND suppression, sleep/resume recovery, and customizable global hotkeys (`Ctrl+Alt+A`, `Ctrl+Alt+P`).
- **Performance Hardening & Diagnostics:** Deterministic COM RCW cleanup, cached GDI+ tray icon rendering, lazy-loaded Settings window, local rolling file logger, and optional manual GitHub Release update checker.
- **CI/CD & Windows Installer:** GitHub Actions build/test/release workflows and per-user Inno Setup 6 installer script.
