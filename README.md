<div align="center">
  <img src="src/SgaPods.App/Assets/sgapods_icon.png" alt="SgaPods Logo" width="96" height="96" />
  <h1>SgaPods</h1>
  <p><strong>A modern, lightweight, 100% driverless AirPods companion for Windows 11.</strong></p>

  <p>
    <img src="https://img.shields.io/badge/Windows-11%20%2F%2010-0078D4?style=flat-square&logo=windows" alt="Windows 11" />
    <img src="https://img.shields.io/badge/.NET-8.0-512BD4?style=flat-square&logo=dotnet" alt=".NET 8" />
    <img src="https://img.shields.io/badge/License-MIT-22C55E?style=flat-square" alt="MIT License" />
    <a href="https://github.com/SerkanSgap/SgaPods/actions/workflows/build.yml">
      <img src="https://github.com/SerkanSgap/SgaPods/actions/workflows/build.yml/badge.svg" alt="Build CI" />
    </a>
  </p>
</div>

---

## Overview

**SgaPods** brings an effortless, Apple-inspired AirPods experience to Windows 11 **without touching Secure Boot, enabling Windows test-signing, disabling Windows Defender, or installing any third-party kernel drivers.**

Instead of forcing risky workarounds, SgaPods solves the real daily Windows pain points cleanly in user-mode: instant battery & lid popups, zero-config Bluetooth binding, automatic protection against muffled Hands-Free (HFP) audio drops, smart ear detection, and an active **Windows Battery Saver Engine**.

<div align="center">
  <img src="src/SgaPods.App/Assets/airpods_pro.png" alt="AirPods Pro Render" height="120" />
  &nbsp;&nbsp;&nbsp;
  <img src="src/SgaPods.App/Assets/airpods_stem.png" alt="AirPods Stem Render" height="120" />
  &nbsp;&nbsp;&nbsp;
  <img src="src/SgaPods.App/Assets/airpods_max.png" alt="AirPods Max Render" height="120" />
</div>

---

## Download & Install

Grab the latest release from the [Releases](https://github.com/SerkanSgap/SgaPods/releases) page — **no `.NET` installation required:**

- **`SgaPods-Setup-win-x64.exe` (Recommended):** Standard Windows installer (per-user, no admin prompt, Start Menu shortcut, optional Launch at Startup, clean uninstaller).
- **`SgaPods-Portable-win-x64.exe`:** Zero-install standalone single-file executable — double-click and run from anywhere.
- **`SgaPods-Lite-win-x64.zip`:** Compact (~26 MB) single-file package if you already have the .NET 8 Desktop Runtime installed.

> **SmartScreen Note:** Like most independent open-source Windows apps, binaries are not signed with a paid EV certificate. If Windows SmartScreen prompts on first launch, click **More info → Run anyway** (or build directly from source below).

---

## Key Features

- **100% Driverless & Safe:** Works out of the box on locked-down, Secure Boot-enabled Windows 11 machines with zero impact on anti-cheat software or BitLocker.
- **Studio Product Renders & Windows 11 Mica UI:** Transparent 3D product hero visuals with live radial status glow, Windows 11 Mica Settings backdrop, Fluent Light/Dark controls, and dynamic system tray battery badge.
- **Zero-Friction Auto-Bind:** Automatically detects and binds your paired Apple headset in Windows Bluetooth on first launch.
- **Live Automatic HFP Shield (Language-Independent):** Uses CoreAudio `IDeviceTopology` hardware filter matching (works on Turkish, English, and all Windows locales) plus `IMMNotificationClient` live callbacks to switch back to your PC microphone whenever games or calls try to force AirPods into muffled Hands-Free audio.
- **Windows Battery Saver Engine:**
  - **Passive BLE Scanning:** Listens without blasting continuous active `SCAN_REQ` packets at your earbuds.
  - **Stereo-Only Connect Mode:** Connects A2DP Stereo only and actively drops the power-hungry HFP radio if you use an external/PC microphone.
  - **Idle Auto-Sleep:** Disconnects after configurable inactivity and optionally restores your desktop speakers.
  - **Phantom Audio Drain Detector:** Uses `IAudioMeterInformation` peak metering to flag silent background apps holding your AirPods A2DP stream awake.
- **Smart Ear Detection:** Choose between **Mac-style (pause when either earbud is removed)** or **pause only when both are removed**, with configurable debounce and single-bud-in-case support.
- **Interactive Flyout & Audio Drawer:** Click the tray icon (or press `Ctrl+Alt+P`) for battery rings, master volume/mute slider, 4-state audio banner, and quick Output / Microphone switcher.
- **Fullscreen DND & Sleep Recovery:** Suppresses automatic popups during fullscreen games/presentations (`SHQueryUserNotificationState`) and recovers cleanly when Windows wakes from sleep.
- **Customizable Global Hotkeys & Bilingual UI:** Configurable `Ctrl+Alt+A` (Connect/Disconnect) and `Ctrl+Alt+P` (Toggle Card) shortcuts with conflict indicators, plus live English / Turkish switching.

---

## Why Driverless?

| Capability | SgaPods (Driverless User-Mode) | Kernel-Driver Approaches |
| --- | --- | --- |
| **Security & Secure Boot** | No BIOS changes, no `testsigning`, Defender safe | Often requires unsigned drivers or policy bypasses |
| **Battery, Lid Popup, Ear Pause** | Yes (Apple Continuity BLE) | Yes |
| **HFP Muffing Protection & A2DP Control** | Yes (CoreAudio COM + `IKsControl`) | Yes |
| **ANC / Transparency Switching** | Not available without AAP kernel driver | Requires L2CAP `PSM 0x1001` kernel driver |

> SgaPods keeps an explicit abstraction seam (`IAccessoryControlChannel` in `SgaPods.Core`) so optional ANC/AAP plugins can be added cleanly in the future without compromising core safety.

---

## Architecture

```text
SgaPods/
├── src/
│   ├── SgaPods.Core/        # Pure .NET 8 domain models, Apple BLE parser, state tracker, Battery Saver coordinator
│   ├── SgaPods.Windows/     # WinRT BLE/Media, IKsControl BtAudio link, CoreAudio COM & metering, DWM Mica, Hotkeys
│   └── SgaPods.App/         # WPF + Fluent theme desktop UI, studio PNG assets, themed system tray
├── tests/
│   └── SgaPods.Core.Tests/  # Deterministic xUnit suite (hardware-independent)
└── installer/
    └── SgaPods.iss          # Per-user Inno Setup 6 installer script
```

---

## Build & Run

**Prerequisites:** Windows 10 (19041+) or Windows 11 x64, [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0).

```powershell
# Build & run unit tests
dotnet build SgaPods.sln -c Release
dotnet test SgaPods.sln -c Release

# Launch app
dotnet run --project src/SgaPods.App/SgaPods.App.csproj -c Release
```

Publish a portable single-file executable:

```powershell
dotnet publish src/SgaPods.App/SgaPods.App.csproj `
  -c Release -r win-x64 --self-contained false `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:DebugType=None -p:DebugSymbols=false -o publish/win-x64
```

Verify UI startup cleanly from CLI:

```powershell
.\publish\win-x64\SgaPods.exe --smoke-test
```

---

## Privacy

- **Zero telemetry, zero background network calls.** Network requests occur **only** when you explicitly click **Check for Updates** in Settings (single GET to GitHub's latest release API).
- Bluetooth MAC addresses in diagnostics are masked (`XX:XX:XX:XX:XX:AB`).
- Settings and rolling logs stay strictly local under `%LOCALAPPDATA%\SgaPods`.

---

## License

Licensed under the [MIT License](LICENSE).
