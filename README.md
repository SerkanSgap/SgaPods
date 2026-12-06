<div align="center">
  <img src="src/SgaPods.App/Assets/sgapods_icon.png" alt="SgaPods Logo" width="96" height="96" />
  <h1>SgaPods</h1>
  <p><strong>Apple-style AirPods experience on Windows 11 & 10 — simple, lightweight, and 100% safe.</strong></p>

  <p>
    <a href="https://github.com/SerkanSgap/SgaPods/releases/latest">
      <img src="https://img.shields.io/badge/Download-Latest%20Release-0078D4?style=for-the-badge&logo=windows" alt="Download Latest Release" />
    </a>
  </p>

  <p>
    <img src="https://img.shields.io/badge/Windows-11%20%2F%2010%20(x64)-0078D4?style=flat-square" alt="Windows 11 and 10" />
    <img src="https://img.shields.io/badge/.NET-Zero%20Prerequisites-22C55E?style=flat-square" alt="Zero Prerequisites" />
    <img src="https://img.shields.io/badge/License-MIT-3B82F6?style=flat-square" alt="MIT License" />
    <a href="https://github.com/SerkanSgap/SgaPods/actions/workflows/build.yml">
      <img src="https://github.com/SerkanSgap/SgaPods/actions/workflows/build.yml/badge.svg" alt="Build CI" />
    </a>
  </p>

  <br />
  <img src="src/SgaPods.App/Assets/airpods_pro.png" alt="AirPods Pro" height="115" />
  &nbsp;&nbsp;&nbsp;
  <img src="src/SgaPods.App/Assets/airpods_stem.png" alt="AirPods" height="115" />
  &nbsp;&nbsp;&nbsp;
  <img src="src/SgaPods.App/Assets/airpods_max.png" alt="AirPods Max" height="115" />
</div>

---

## Download & Get Started

No extra runtimes, no BIOS changes, and no third-party drivers required. Pick one of the two builds from the **[Releases](https://github.com/SerkanSgap/SgaPods/releases/latest)** page:

| Download | Best For | Size | Notes |
| --- | --- | --- | --- |
| **`SgaPods-Setup-win-x64.exe`** *(Recommended)* | Most users | ~52 MB | Standard Windows installer (no admin prompt, Start Menu shortcut, optional Launch at Startup, clean uninstaller) |
| **`SgaPods-Portable-win-x64.exe`** | No installation | ~75 MB | Single standalone `.exe` — double-click and run from anywhere |
| `SgaPods-Lite-win-x64.zip` | Users who already have .NET 8 | ~26 MB | Smaller download if .NET 8 Desktop Runtime is already installed |

### Quick 3-Step Setup
1. **Pair your AirPods** once in Windows Settings → *Bluetooth & devices*.
2. **Install or open SgaPods** — it sits quietly in your bottom-right system tray and automatically binds your AirPods.
3. **Click the tray icon** (or press `Ctrl + Alt + P`) anytime to check battery levels, switch audio, or connect/disconnect in one click.

> **Windows SmartScreen Note:** Like most independent open-source Windows apps, SgaPods is not signed with a commercial EV certificate. If Windows Defender SmartScreen asks on first run, click **More info → Run anyway** (or compile from source below).

> **WinGet Packaging:** Community package manifests targeting `SerkanSgap.SgaPods` (`v1.2.0`) are staged under [`winget/`](winget/README.md) for submission to `microsoft/winget-pkgs`.

---

## Screenshots

| Live Battery & Audio Flyout | Hands-Free Guard & Battery Saver Settings |
| :---: | :---: |
| <img src="docs/screenshots/popup-dark.png" alt="SgaPods Live Battery and Audio Flyout" width="340" /> | <img src="docs/screenshots/settings-dark.png" alt="SgaPods Settings Window" width="520" /> |

---

## What SgaPods Does

- **Instant Battery & Lid Popups:** See Left, Right, and Charging Case battery levels, charging indicators, and an adaptive remaining playback estimate (`~Xh Ym`) in a clean Windows 11 flyout card, plus a live percentage badge in the system tray.
- **1-Click Windows Hands-Free Telephony Kill Switch:** Disable or re-enable Windows' Bluetooth Hands-Free Telephony (HFP/HSP) service directly from Settings or the system tray menu without digging through Control Panel — locking AirPods into pure A2DP Stereo audio.
- **Multi-Device Quick Switcher & Single-Instance Wake:** Switch between paired/recent AirPods & Beats devices from the tray menu; launching SgaPods again wakes the active battery flyout instead of failing silently.
- **1-Click Verified In-App Updates:** Optional 24-hour background release check plus one-click installer download verified against GitHub Release `SHA256SUMS.txt`.
- **Fixes Muffled Audio in Games & Calls:** Windows often drops AirPods into low-quality "Hands-Free" audio the moment Discord, Zoom, or a game accesses the microphone. SgaPods automatically keeps your PC microphone active so your AirPods stay in crisp Stereo sound.
- **Smart Auto-Pause:** Pauses music or video when you take an earbud out (Mac-style any-ear or both-ears mode) and only resumes if SgaPods paused it.
- **Windows Battery Saver Engine:**
  - Uses passive Bluetooth listening so Windows doesn't constantly wake your earbuds.
  - Optional **Stereo-Only Mode** to disconnect the power-hungry Hands-Free voice radio when using a desk/laptop mic.
  - Optional **Idle Auto-Sleep** to disconnect after inactivity and switch audio back to your speakers.
  - Detects silent background apps (like idle browser tabs) keeping your AirPods awake.
- **Quick Volume & Audio Switcher:** Adjust master volume, mute, or switch output speakers and microphones directly from the SgaPods flyout without opening Windows Settings.
- **Game & Presentation Friendly:** Automatically hides lid-open popups and battery alerts while playing fullscreen games or presenting.
- **Customizable Global Shortcuts:** Press `Ctrl + Alt + P` to toggle the battery card or `Ctrl + Alt + A` to connect/disconnect from anywhere (customizable in Settings).
- **100% Safe & Bilingual:** Works with Secure Boot, anti-cheat software, and BitLocker untouched. Full **English** and **Turkish** UI with Light, Dark, and Windows 11 Mica themes.

---

## Supported Devices

- **AirPods:** 1st Gen, 2nd Gen, 3rd Gen, AirPods 4, AirPods 4 (ANC)
- **AirPods Pro:** 1st Gen, 2nd Gen (Lightning & USB-C)
- **AirPods Max:** Lightning & USB-C
- **Beats:** Beats Fit Pro, Powerbeats Pro, Beats Studio Buds / Buds+, Beats Solo 3, Beats Studio 3, Beats Flex, BeatsX, Powerbeats 3 / 4

> **Honest Note on Noise Control (ANC / Transparency):** Switching ANC or Transparency from Windows software requires an unsigned kernel driver or turning off Secure Boot. To keep your PC 100% safe and trouble-free, SgaPods deliberately stays driverless — you can switch ANC/Transparency anytime directly by squeezing your AirPods stem.

---

## FAQ

<details>
<summary><strong>Why does battery percentage step in 10% increments?</strong></summary>

Apple broadcasts AirPods battery status over Bluetooth Low Energy (BLE) in `0–10` steps (`10%`, `20%`, ..., `100%`). Reading `1%` granularity requires the proprietary L2CAP AAP kernel channel.
</details>

<details>
<summary><strong>Why did Windows SmartScreen warn when opening the .exe?</strong></summary>

Code-signing certificates for open-source desktop apps cost hundreds of dollars per year. All SgaPods builds are compiled directly from this public source code via GitHub Actions with SHA-256 checksums (`SHA256SUMS.txt`) included on every release.
</details>

<details>
<summary><strong>Does SgaPods collect telemetry or run network requests?</strong></summary>

No. SgaPods sends **zero telemetry**. The only network request is GitHub Releases update checking (`api.github.com/repos/SerkanSgap/SgaPods/releases/latest`), which can be toggled off anytime in Settings → *Device & Link* (and all installers are verified with `SHA256SUMS.txt`). Diagnostics mask Bluetooth MAC addresses (`XX:XX:XX:XX:XX:AB`).
</details>

---

## For Developers

### Project Structure

```text
SgaPods/
├── src/
│   ├── SgaPods.Core/        # Pure .NET 8 models, Apple BLE parser, state tracker & Battery Saver coordinator
│   ├── SgaPods.Windows/     # WinRT BLE/Media, IKsControl audio link, CoreAudio COM & metering, DWM Mica, Hotkeys
│   └── SgaPods.App/         # WPF + Fluent theme UI, studio PNG assets, themed system tray
├── tests/
│   └── SgaPods.Core.Tests/  # Hardware-independent xUnit test suite
└── installer/
    └── SgaPods.iss          # Inno Setup 6 per-user Windows installer script
```

### Build, Test & Verify Locally

**Prerequisites:** Windows 10 (build 19041+) or Windows 11 x64, [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0).

```powershell
# Restore, build, and run all unit tests
dotnet build SgaPods.sln -c Release
dotnet test SgaPods.sln -c Release --no-build

# Run from source
dotnet run --project src/SgaPods.App/SgaPods.App.csproj -c Release
```

Publish a zero-prerequisite standalone executable and run the UI smoke verification:

```powershell
dotnet publish src/SgaPods.App/SgaPods.App.csproj `
  -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=true -o publish/win-x64

.\publish\win-x64\SgaPods.exe --smoke-test
```

Contributions are welcome — see [CONTRIBUTING.md](CONTRIBUTING.md) and [CHANGELOG.md](CHANGELOG.md).

---

## License

Licensed under the [MIT License](LICENSE).
