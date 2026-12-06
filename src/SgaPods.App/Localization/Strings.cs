using System;
using System.Collections.Generic;
using System.Globalization;

namespace SgaPods.App.Localization;

public static class Strings
{
    private static string _activeLanguage = ResolveLanguage(string.Empty);

    public static event EventHandler? LanguageChanged;

    public static string ActiveLanguage => _activeLanguage;

    public static void SetLanguage(string languageSetting)
    {
        string resolved = ResolveLanguage(languageSetting);
        if (_activeLanguage == resolved)
        {
            return;
        }
        _activeLanguage = resolved;
        LanguageChanged?.Invoke(null, EventArgs.Empty);
    }

    private static string ResolveLanguage(string setting)
    {
        if (string.Equals(setting, "tr", StringComparison.OrdinalIgnoreCase))
        {
            return "tr";
        }
        if (string.Equals(setting, "en", StringComparison.OrdinalIgnoreCase))
        {
            return "en";
        }

        return CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("tr", StringComparison.OrdinalIgnoreCase)
            ? "tr"
            : "en";
    }

    private static bool IsTr => _activeLanguage == "tr";

    public static string AppTitle => "SgaPods";
    public static string Left => IsTr ? "Sol" : "Left";
    public static string Right => IsTr ? "Sağ" : "Right";
    public static string Case => IsTr ? "Kutu" : "Case";
    public static string HeadsetBattery => IsTr ? "Pil" : "Battery";
    public static string Charging => IsTr ? "Şarj oluyor" : "Charging";
    public static string InEar => IsTr ? "Kulakta" : "In Ear";
    public static string OutOfEar => IsTr ? "Çıkarılmış" : "Out of Ear";
    public static string InCase => IsTr ? "Kutuda" : "In Case";
    public static string Connected => IsTr ? "Bağlı" : "Connected";
    public static string Disconnected => IsTr ? "Bağlı Değil" : "Disconnected";
    public static string Connect => IsTr ? "Bağlan" : "Connect";
    public static string Disconnect => IsTr ? "Bağlantıyı Kes" : "Disconnect";
    public static string BindDeviceHint => IsTr ? "Ayarlardan Cihaz Seç" : "Select Device in Settings";
    public static string ShowBatteryCard => IsTr ? "Pil Kartını Göster" : "Show Battery Card";
    public static string Settings => IsTr ? "Ayarlar" : "Settings";
    public static string Quit => IsTr ? "Çıkış" : "Quit";
    public static string WaitingForSignal => IsTr
        ? "Yakındaki AirPods sinyali bekleniyor..."
        : "Waiting for nearby AirPods signal...";
    public static string DriverlessBadge => IsTr ? "Sürücüsüz BLE Modu" : "Driverless BLE Mode";

    public static string AudioStereoOk => IsTr ? "Yüksek Kalite Stereo (A2DP)" : "High Quality Stereo (A2DP)";
    public static string AudioHfpWarning => IsTr
        ? "Hands-Free (HFP) Aktif — Ses Kalitesi Düşük"
        : "Hands-Free (HFP) Active — Reduced Audio Quality";
    public static string AudioDisconnected => IsTr ? "Windows sesine bağlı değil" : "Not connected to Windows audio";
    public static string AudioPairHint => IsTr ? "Windows Bluetooth'a eşleştirin" : "Pair in Windows Bluetooth";
    public static string AudioOutputElsewhere => IsTr ? "Bağlı • Ses başka cihazda" : "Connected • Audio on another device";
    public static string OpenBluetoothSettings => IsTr ? "Bluetooth Ayarları" : "Bluetooth Settings";
    public static string SwitchAudioToAirPods => IsTr ? "Sesi AirPods'a Al" : "Switch Audio Here";
    public static string RestoreStereo => IsTr ? "Stereo'ya Dön" : "Restore Stereo";
    public static string HfpAutoGuardTitle => IsTr ? "Otomatik HFP Kalkanı (Stereo Koru)" : "Automatic HFP Shield (Keep Stereo)";
    public static string HfpAutoGuardDesc => IsTr
        ? "Oyun veya görüşme açıldığında Windows'un AirPods'u boğuk Hands-Free moduna düşürmesini engellemek için otomatik olarak PC mikrofonuna geçer."
        : "Automatically keeps a PC microphone active so calls or games don't drop AirPods into muffled Hands-Free mode.";
    public static string HfpAutoGuardChipOn => IsTr ? "HFP Kalkanı: Açık" : "HFP Shield: On";
    public static string HfpAutoGuardChipOff => IsTr ? "HFP Kalkanı: Kapalı" : "HFP Shield: Off";
    public static string HfpFixedToast(string micName) => IsTr
        ? $"Stereo ses korundu — Mikrofon: {micName}"
        : $"Stereo audio protected — Mic: {micName}";
    public static string VolumeLabel => IsTr ? "Ses Düzeyi" : "Volume";
    public static string Connecting => IsTr ? "Bağlanıyor..." : "Connecting...";
    public static string Disconnecting => IsTr ? "Kesiliyor..." : "Disconnecting...";
    public static string HotkeysTitle => IsTr ? "Global Kısayol Tuşları" : "Global Keyboard Shortcuts";
    public static string HotkeysDesc => IsTr
        ? "Ctrl+Alt+A: Bağlan / Kes  •  Ctrl+Alt+P: Pil Kartını Aç/Kapat"
        : "Ctrl+Alt+A: Connect / Disconnect  •  Ctrl+Alt+P: Toggle Battery Card";
    public static string OutputDeviceLabel => IsTr ? "Ses Çıkışı" : "Output";
    public static string MicrophoneLabel => IsTr ? "Mikrofon" : "Microphone";
    public static string SwitchToPcMic => IsTr ? "PC Mikrofonuna Geç" : "Switch to PC Mic";
    public static string NoAltMicFound => IsTr ? "Alternatif mikrofon bulunamadı" : "No alternative mic found";
    public static string AudioOutputLabel => IsTr ? "Aktif Çıkış:" : "Active Output:";
    public static string AudioInputLabel => IsTr ? "Aktif Mikrofon:" : "Active Microphone:";

    public static string LowBatteryTitle => IsTr ? "Düşük Pil Uyarısı" : "Low Battery Alert";
    public static string LowBatteryBody(string component, int percent) => IsTr
        ? $"{component} pili %{percent} seviyesine düştü."
        : $"{component} battery dropped to {percent}%.";

    // Settings Tabs
    public static string TabDevice => IsTr ? "Cihaz & Bağlantı" : "Device & Link";
    public static string TabAudio => IsTr ? "Ses & Kulak" : "Audio & Ear";
    public static string TabAppearance => IsTr ? "Görünüm" : "Appearance";
    public static string TabDiagnostics => IsTr ? "Canlı Tanılama" : "Diagnostics";

    // Settings - Device
    public static string BoundDeviceSection => IsTr ? "Eşleştirilmiş Bluetooth Cihazı" : "Paired Bluetooth Device";
    public static string AutoDetectOption => IsTr ? "Otomatik Algıla (En Yakın Apple Cihazı)" : "Auto-Detect (Nearest Apple Accessory)";
    public static string RefreshDevices => IsTr ? "Listeyi Yenile" : "Refresh List";
    public static string BindSelected => IsTr ? "Seçili Cihazı Bağla" : "Bind Selected";
    public static string AutoConnectAudioTitle => IsTr ? "Ses başlayınca otomatik bağlan" : "Connect automatically when audio plays";
    public static string AutoConnectAudioDesc => IsTr
        ? "Bilgisayarda bir ses/video oynatılmaya başladığında seçili AirPods bağlı değilse otomatik bağlanır."
        : "Automatically connects your selected AirPods when audio playback starts while disconnected.";
    public static string AutoStartTitle => IsTr ? "Windows ile birlikte başlat" : "Launch at Windows startup";
    public static string AutoStartDesc => IsTr
        ? "Oturum açıldığında SgaPods sistem tepsisinde sessizce başlar."
        : "Starts SgaPods quietly in the system tray when you sign in.";
    public static string RssiFloorTitle => IsTr ? "Minimum Sinyal Gücü (RSSI Eşiği)" : "Minimum Signal Strength (RSSI Floor)";

    // Settings - Audio & Ear
    public static string EarDetectionTitle => IsTr ? "Kulaktan çıkarınca medyayı otomatik duraklat" : "Auto-pause media when removed from ear";
    public static string EarDetectionDesc => IsTr
        ? "AirPods kulaktan çıkarıldığında oynatmayı duraklatır; geri takıldığında yalnızca SgaPods duraklattıysa devam ettirir."
        : "Pauses Windows playback when removed and resumes on re-insert only if SgaPods paused it.";
    public static string EarPauseModeTitle => IsTr ? "Duraklatma davranışı" : "Pause trigger mode";
    public static string EarPauseModeAny => IsTr ? "Tek kulak çıkarınca duraklat (Mac gibi)" : "Pause when either earbud is removed (Mac-style)";
    public static string EarPauseModeBoth => IsTr ? "İki kulak birden çıkarınca duraklat" : "Pause only when both earbuds are removed";
    public static string EarDebounceTitle => IsTr ? "Kulak algılama tepki süresi (Debounce)" : "Ear detection debounce";
    public static string FallbackOutputTitle => IsTr ? "AirPods ayrılınca varsayılan ses çıkışı" : "Fallback audio output on disconnect";
    public static string FallbackOutputNone => IsTr ? "Değiştirme (Windows varsayılanı)" : "Keep Windows default";
    public static string FullscreenDndTitle => IsTr ? "Tam ekran oyun / sunumda bildirimleri gizle" : "Suppress popups in fullscreen games & presentations";
    public static string FullscreenDndDesc => IsTr
        ? "Tam ekran oyun oynarken veya sunum modundayken kapak açılma kartı ve pil uyarıları otomatik gizlenir."
        : "Silently suppresses automatic lid-open popups and battery alerts during fullscreen games or presentations.";
    public static string AudioDrawerHeader => IsTr ? "Ses Çıkışı ve Mikrofon" : "Audio Output & Microphone";
    public static string PowerSaverTitle => IsTr ? "Pil Tasarruf Motoru (Windows)" : "Battery Saver Engine (Windows)";
    public static string PassiveBleBadge => IsTr
        ? "Pasif BLE Tarama: Aktif ✓ (Sıfır SCAN_REQ)"
        : "Passive BLE Scan: Active ✓ (Zero SCAN_REQ)";
    public static string StereoOnlyTitle => IsTr
        ? "Yalnızca Stereo Modu (HFP Radyosunu Kapat)"
        : "Stereo-Only Mode (Disconnect HFP Radio)";
    public static string StereoOnlyDesc => IsTr
        ? "Harici PC mikrofonun varsa önerilir: AirPods'un yüksek pil tüketen Hands-Free mikrofon profilini kapatır ve yalnızca A2DP Stereo bağlar."
        : "Recommended if you use a PC mic: disconnects AirPods' power-hungry Hands-Free voice link and connects A2DP Stereo only.";
    public static string IdleDisconnectTitle => IsTr
        ? "Sessizlikte otomatik uyku (Bağlantıyı kes)"
        : "Auto-sleep disconnect when idle";
    public static string IdleOff => IsTr ? "Kapalı" : "Off";
    public static string IdleMinutes(int m) => IsTr ? $"{m} dakika" : $"{m} minutes";
    public static string IdleDisconnectToast(int m) => IsTr
        ? $"{m} dk sessizlik sonrası AirPods pil tasarrufu için bağlantı kesildi."
        : $"Disconnected AirPods after {m} min idle to save battery.";
    public static string PhantomSessionsClean => IsTr
        ? "✓ Pil tüketen sessiz arka plan uygulaması yok"
        : "✓ No silent background apps keeping AirPods awake";
    public static string PhantomSessionsWarning(string apps) => IsTr
        ? $"⚡ AirPods'u uyanık tutan sessiz uygulamalar: {apps}"
        : $"⚡ Silent apps keeping AirPods awake: {apps}";
    public static string PhantomPopupChip(string apps) => IsTr
        ? $"⚡ Sessiz pil tüketimi: {apps}"
        : $"⚡ Silent battery drain: {apps}";
    public static string HotkeyConnectLabel => IsTr ? "Bağlan / Kes Kısayolu:" : "Connect / Disconnect:";
    public static string HotkeyPopupLabel => IsTr ? "Pil Kartı Kısayolu:" : "Toggle Card:";
    public static string HotkeyStatusOk => IsTr ? "Aktif ✓" : "Active ✓";
    public static string HotkeyStatusConflict => IsTr ? "Çakışma / Geçersiz ⚠" : "Conflict / Invalid ⚠";
    public static string HotkeyApply => IsTr ? "Uygula" : "Apply";
    public static string HfpGuardTitle => IsTr ? "Hands-Free (HFP) Ses Kalitesi Koruması" : "Hands-Free (HFP) Audio Quality Guard";
    public static string HfpGuardDesc => IsTr
        ? "Oyun veya görüşme uygulamaları Bluetooth mikrofonunu açtığında Windows kulaklık sesini boğuk HFP moduna düşürür. Buradan anında PC mikrofonuna geçip Stereo (A2DP) sesini geri alabilirsin."
        : "When calls or games activate the Bluetooth mic, Windows drops output quality to HFP. Switch to a PC microphone here to restore full A2DP Stereo.";
    public static string HandsfreeTitle => IsTr
        ? "Windows Hands-Free Telephony (HFP Servisi)"
        : "Windows Hands-Free Telephony (HFP Service)";
    public static string HandsfreeDesc => IsTr
        ? "Windows Bluetooth ayarlarından tek tek menü gezmeden AirPods'un boğuk mikrofon/telefon servisini sürücü seviyesinde kapatır veya geri açar. (Kısa bir yönetici onayı ister.)"
        : "Toggles Windows' built-in Bluetooth Hands-Free Telephony service without digging through Control Panel. Requires a brief administrator confirmation.";
    public static string HandsfreeStateDisabled(string? device) => IsTr
        ? (string.IsNullOrWhiteSpace(device)
            ? "✓ Hands-Free Telephony kapalı (Saf A2DP Stereo)"
            : $"✓ {device}: Hands-Free Telephony kapalı (Saf A2DP Stereo)")
        : (string.IsNullOrWhiteSpace(device)
            ? "✓ Hands-Free Telephony is disabled (Pure A2DP Stereo)"
            : $"✓ {device}: Hands-Free Telephony is disabled (Pure A2DP Stereo)");
    public static string HandsfreeStateEnabled(string? device) => IsTr
        ? (string.IsNullOrWhiteSpace(device)
            ? "⚠ Hands-Free Telephony açık (Kalite düşüşüne neden olabilir)"
            : $"⚠ {device}: Hands-Free Telephony açık (Kalite düşüşüne neden olabilir)")
        : (string.IsNullOrWhiteSpace(device)
            ? "⚠ Hands-Free Telephony is enabled (May degrade audio quality)"
            : $"⚠ {device}: Hands-Free Telephony is enabled (May degrade audio quality)");
    public static string HandsfreeStateUnavailable => IsTr
        ? "Eşleştirilmiş bir AirPods / Bluetooth kulaklık seçin veya bağlayın."
        : "Pair or select your AirPods / Bluetooth headset first.";
    public static string HandsfreeDisableButton => IsTr
        ? "Hands-Free Telephony'yi Kapat"
        : "Disable Hands-Free Telephony";
    public static string HandsfreeEnableButton => IsTr
        ? "Yeniden Aç"
        : "Re-enable";
    public static string HandsfreeUacCancelled => IsTr
        ? "Yönetici (UAC) onayı iptal edildi."
        : "Administrator (UAC) confirmation was cancelled.";
    public static string HandsfreeOperationFailed(int? code) => IsTr
        ? $"İşlem tamamlanamadı (Kod: {code ?? -1})."
        : $"Operation could not be completed (Code: {code ?? -1}).";
    public static string TrayHandsfreeDisabled => IsTr
        ? "✓ Hands-Free Telephony: Kapalı (Yeniden Aç)"
        : "✓ Hands-Free Telephony: Off (Re-enable)";
    public static string TrayHandsfreeEnabled => IsTr
        ? "⚠ Hands-Free Telephony: Açık (Kapat)"
        : "⚠ Hands-Free Telephony: On (Disable)";
    public static string HandsfreeToggledToast(bool enabled) => IsTr
        ? (enabled ? "Hands-Free Telephony yeniden açıldı." : "Hands-Free Telephony kapatıldı (Saf A2DP Stereo).")
        : (enabled ? "Hands-Free Telephony re-enabled." : "Hands-Free Telephony disabled (Pure A2DP Stereo).");
    public static string TraySwitchDevice => IsTr ? "Cihaz Değiştir" : "Switch Device";
    public static string EstimatedRemaining(TimeSpan remaining)
    {
        int totalMins = Math.Max(1, (int)Math.Round(remaining.TotalMinutes));
        int h = totalMins / 60;
        int m = totalMins % 60;
        if (IsTr)
        {
            return h > 0 ? $"~{h}s {m}dk" : $"~{m}dk";
        }
        return h > 0 ? $"~{h}h {m}m" : $"~{m}m";
    }
    public static string RefreshAudioStatus => IsTr ? "Ses Profilini Kontrol Et" : "Check Audio Profile";

    // Settings - Appearance
    public static string ThemeTitle => IsTr ? "Tema" : "Theme";
    public static string ThemeSystem => IsTr ? "Sistem Varsayılanı" : "System Default";
    public static string ThemeLight => IsTr ? "Açık" : "Light";
    public static string ThemeDark => IsTr ? "Koyu" : "Dark";
    public static string LanguageTitle => IsTr ? "Dil / Language" : "Language / Dil";
    public static string LanguageAuto => IsTr ? "Otomatik (Sistem)" : "Auto (System)";
    public static string TrayStyleTitle => IsTr ? "Tepsi Simgesi Pil Göstergesi" : "Tray Icon Battery Display";
    public static string TrayStyleAlways => IsTr ? "Bağlıyken yüzde göster" : "Show percentage when connected";
    public static string TrayStyleLow => IsTr ? "Sadece düşük pilde yüzde" : "Percentage when low battery";
    public static string TrayStyleIcon => IsTr ? "Yalnızca simge" : "Icon only";
    public static string LidPopupTitle => IsTr ? "Kutu kapağı açıldığında pil kartını göster" : "Show battery card when case lid opens";
    public static string LowBatteryAlertTitle => IsTr ? "Düşük pil uyarısı gönder" : "Send low battery alerts";
    public static string LowBatteryThresholdTitle => IsTr ? "Düşük pil eşiği" : "Low battery threshold";
    public static string PreviewPopupButton => IsTr ? "Önizleme Kartını Göster" : "Preview Battery Card";

    // Settings - Diagnostics
    public static string DiagnosticsTitle => IsTr ? "Canlı Apple BLE Paket Akışı (MAC Maskeli)" : "Live Apple BLE Packet Stream (Masked MAC)";
    public static string ScannerRunningText => IsTr ? "BLE Tarayıcı: Çalışıyor" : "BLE Scanner: Running";
    public static string ScannerStoppedText => IsTr ? "BLE Tarayıcı: Durdu" : "BLE Scanner: Stopped";
    public static string CopyDiagnostics => IsTr ? "Raporu Kopyala" : "Copy Report";
    public static string Copied => IsTr ? "Kopyalandı!" : "Copied!";
    public static string AutoCheckUpdatesTitle => IsTr
        ? "Güncellemeleri arka planda otomatik denetle (24 saatte bir)"
        : "Automatically check for updates in background (every 24h)";
    public static string CheckForUpdates => IsTr ? "Güncellemeleri Denetle" : "Check for Updates";
    public static string CheckingUpdates => IsTr ? "Kontrol ediliyor..." : "Checking...";
    public static string UpToDate => IsTr ? "Güncel (v1.2.0) ✓" : "Up to date (v1.2.0) ✓";
    public static string UpdateAvailable(string ver) => IsTr ? $"Yeni sürüm hazır: v{ver}" : $"Update ready: v{ver}";
    public static string DownloadAndInstallUpdate(string ver) => IsTr ? $"v{ver} İndir ve Kur" : $"Download & Install v{ver}";
    public static string DownloadingUpdate(int pct) => IsTr ? $"İndiriliyor... %{pct}" : $"Downloading... {pct}%";
    public static string VerifyingUpdate => IsTr ? "SHA-256 doğrulanıyor..." : "Verifying SHA-256...";
    public static string UpdateVerifyFailed => IsTr ? "Güncelleme doğrulaması başarısız" : "Update verification failed";
    public static string UpdateAvailableToast(string ver) => IsTr
        ? $"SgaPods v{ver} yayınlandı. Ayarlar penceresinden tek tıkla güncelleyebilirsin."
        : $"SgaPods v{ver} is available. Open Settings to install in one click.";
    public static string UpdateCheckFailed => IsTr ? "Kontrol başarısız" : "Check failed";
    public static string OpenLogsFolder => IsTr ? "Log Klasörünü Aç" : "Open Logs";
}
