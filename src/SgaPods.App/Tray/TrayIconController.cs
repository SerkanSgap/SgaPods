using System;
using System.Collections.Generic;
using SgaPods.App.Localization;
using SgaPods.Core.Abstractions;
using SgaPods.Core.Models;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace SgaPods.App.Tray;

public sealed class TrayIconController : IDisposable
{
    private sealed class ThemedColorTable(bool dark) : Forms.ProfessionalColorTable
    {
        private readonly Drawing.Color _bg = dark ? Drawing.Color.FromArgb(0x22, 0x25, 0x2E) : Drawing.Color.FromArgb(0xFF, 0xFF, 0xFF);
        private readonly Drawing.Color _hover = dark ? Drawing.Color.FromArgb(0x2F, 0x35, 0x44) : Drawing.Color.FromArgb(0xEB, 0xF0, 0xF7);
        private readonly Drawing.Color _border = dark ? Drawing.Color.FromArgb(0x34, 0x39, 0x47) : Drawing.Color.FromArgb(0xDD, 0xE3, 0xEC);

        public override Drawing.Color ToolStripDropDownBackground => _bg;
        public override Drawing.Color MenuBorder => _border;
        public override Drawing.Color MenuItemBorder => _hover;
        public override Drawing.Color MenuItemSelected => _hover;
        public override Drawing.Color MenuItemSelectedGradientBegin => _hover;
        public override Drawing.Color MenuItemSelectedGradientEnd => _hover;
        public override Drawing.Color ImageMarginGradientBegin => _bg;
        public override Drawing.Color ImageMarginGradientMiddle => _bg;
        public override Drawing.Color ImageMarginGradientEnd => _bg;
        public override Drawing.Color SeparatorDark => _border;
        public override Drawing.Color SeparatorLight => _border;
    }

    private sealed class ThemedMenuRenderer(bool dark) : Forms.ToolStripProfessionalRenderer(new ThemedColorTable(dark))
    {
        private readonly Drawing.Color _fg = dark ? Drawing.Color.FromArgb(0xF3, 0xF5, 0xF8) : Drawing.Color.FromArgb(0x15, 0x19, 0x22);
        private readonly Drawing.Color _muted = dark ? Drawing.Color.FromArgb(0x9B, 0xA3, 0xB4) : Drawing.Color.FromArgb(0x5B, 0x65, 0x76);

        protected override void OnRenderItemText(Forms.ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled ? _fg : _muted;
            base.OnRenderItemText(e);
        }
    }

    private readonly Forms.NotifyIcon _notifyIcon;
    private readonly Forms.ContextMenuStrip _menu;
    private readonly Forms.ToolStripMenuItem _headerItem;
    private readonly Forms.ToolStripMenuItem _connectItem;
    private readonly Forms.ToolStripMenuItem _switchDeviceItem;
    private readonly Forms.ToolStripMenuItem _switchOutputItem;
    private readonly Forms.ToolStripMenuItem _audioStatusItem;
    private readonly Forms.ToolStripMenuItem _autoHfpItem;
    private readonly Forms.ToolStripMenuItem _handsfreeItem;
    private readonly Forms.ToolStripMenuItem _switchMicItem;
    private readonly Forms.ToolStripMenuItem _showPopupItem;
    private readonly Forms.ToolStripMenuItem _settingsItem;
    private readonly Forms.ToolStripMenuItem _quitItem;

    private Drawing.Icon? _currentIcon;
    private int? _lastRenderedBadgePercent;
    private bool _lastRenderedDarkTheme;
    private string _lastTooltipText = string.Empty;
    private AccessorySnapshot? _lastSnapshot;
    private AudioProfileStatus _lastAudioStatus = AudioProfileStatus.Empty;
    private AppSettings _settings = new();
    private HandsfreeServiceState _handsfreeState = HandsfreeServiceState.Unknown;
    private IReadOnlyList<SavedDeviceProfile> _availableDevices = Array.Empty<SavedDeviceProfile>();
    private bool _isDarkTheme;
    private bool _appliedDarkMenu;
    private bool _disposed;

    public TrayIconController()
    {
        _menu = new Forms.ContextMenuStrip
        {
            ShowImageMargin = true,
            Font = new Drawing.Font("Segoe UI", 9.5f)
        };
        _headerItem = new Forms.ToolStripMenuItem { Enabled = false };
        _connectItem = new Forms.ToolStripMenuItem();
        _switchDeviceItem = new Forms.ToolStripMenuItem();
        _switchOutputItem = new Forms.ToolStripMenuItem();
        _audioStatusItem = new Forms.ToolStripMenuItem { Enabled = false };
        _autoHfpItem = new Forms.ToolStripMenuItem();
        _handsfreeItem = new Forms.ToolStripMenuItem();
        _switchMicItem = new Forms.ToolStripMenuItem();
        _showPopupItem = new Forms.ToolStripMenuItem();
        _settingsItem = new Forms.ToolStripMenuItem();
        _quitItem = new Forms.ToolStripMenuItem();

        _connectItem.Click += (_, _) => ConnectToggleRequested?.Invoke(this, EventArgs.Empty);
        _switchOutputItem.Click += (_, _) => SwitchOutputToAirPodsRequested?.Invoke(this, EventArgs.Empty);
        _autoHfpItem.Click += (_, _) => ToggleAutoHfpRequested?.Invoke(this, EventArgs.Empty);
        _handsfreeItem.Click += (_, _) => ToggleHandsfreeRequested?.Invoke(this, EventArgs.Empty);
        _showPopupItem.Click += (_, _) => ShowPopupRequested?.Invoke(this, EventArgs.Empty);
        _settingsItem.Click += (_, _) => ShowSettingsRequested?.Invoke(this, EventArgs.Empty);
        _quitItem.Click += (_, _) => QuitRequested?.Invoke(this, EventArgs.Empty);

        _menu.Items.Add(_headerItem);
        _menu.Items.Add(new Forms.ToolStripSeparator());
        _menu.Items.Add(_connectItem);
        _menu.Items.Add(_switchDeviceItem);
        _menu.Items.Add(_switchOutputItem);
        _menu.Items.Add(_audioStatusItem);
        _menu.Items.Add(_autoHfpItem);
        _menu.Items.Add(_handsfreeItem);
        _menu.Items.Add(_switchMicItem);
        _menu.Items.Add(new Forms.ToolStripSeparator());
        _menu.Items.Add(_showPopupItem);
        _menu.Items.Add(_settingsItem);
        _menu.Items.Add(new Forms.ToolStripSeparator());
        _menu.Items.Add(_quitItem);

        _menu.Opening += (_, _) => RefreshMenuItems();

        ApplyMenuTheme(dark: false, force: true);

        _notifyIcon = new Forms.NotifyIcon
        {
            ContextMenuStrip = _menu,
            Visible = true
        };
        _notifyIcon.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left)
            {
                ShowPopupRequested?.Invoke(this, EventArgs.Empty);
            }
        };

        UpdateTooltip();
        RedrawIcon();
    }

    public event EventHandler? ShowPopupRequested;
    public event EventHandler? ShowSettingsRequested;
    public event EventHandler? ConnectToggleRequested;
    public event EventHandler? SwitchOutputToAirPodsRequested;
    public event EventHandler? ToggleAutoHfpRequested;
    public event EventHandler? ToggleHandsfreeRequested;
    public event EventHandler<SavedDeviceProfile>? SwitchDeviceRequested;
    public event EventHandler<string>? SwitchMicrophoneRequested;
    public event EventHandler? QuitRequested;

    public void UpdateHandsfreeState(HandsfreeServiceState state)
    {
        _handsfreeState = state;
        if (_menu.Visible)
        {
            RefreshMenuItems();
        }
    }

    public void UpdateAvailableDevices(IReadOnlyList<SavedDeviceProfile> devices)
    {
        _availableDevices = devices ?? Array.Empty<SavedDeviceProfile>();
        if (_menu.Visible)
        {
            RefreshMenuItems();
        }
    }

    public void UpdateState(AccessorySnapshot? snapshot, AudioProfileStatus audioStatus, AppSettings settings, bool isDarkTheme)
    {
        _lastSnapshot = snapshot;
        _lastAudioStatus = audioStatus;
        _settings = settings;
        _isDarkTheme = isDarkTheme;

        UpdateTooltip();
        RedrawIcon();

        if (_menu.Visible)
        {
            ApplyMenuTheme(isDarkTheme);
            RefreshMenuItems();
        }
    }

    private void UpdateTooltip()
    {
        string tooltip;
        if (_lastSnapshot is null)
        {
            tooltip = $"SgaPods\n{Strings.WaitingForSignal}";
        }
        else
        {
            string left = _lastSnapshot.Left.IsAvailable ? $"{_lastSnapshot.Left.Percentage}%" : "--";
            string right = _lastSnapshot.Right.IsAvailable ? $"{_lastSnapshot.Right.Percentage}%" : "--";
            string kase = _lastSnapshot.Case.IsAvailable ? $"{_lastSnapshot.Case.Percentage}%" : "--";

            tooltip = _lastSnapshot.Model.HasChargingCase()
                ? $"{_lastSnapshot.DisplayName}\n{Strings.Left}: {left} | {Strings.Right}: {right}\n{Strings.Case}: {kase}"
                : $"{_lastSnapshot.DisplayName}\n{Strings.HeadsetBattery}: {left}";
        }

        string truncated = tooltip.Length > 63 ? tooltip[..63] : tooltip;
        if (!string.Equals(_lastTooltipText, truncated, StringComparison.Ordinal))
        {
            _lastTooltipText = truncated;
            _notifyIcon.Text = truncated;
        }
    }

    private void RefreshMenuItems()
    {
        ApplyMenuTheme(_isDarkTheme);

        _showPopupItem.Text = Strings.ShowBatteryCard;
        _settingsItem.Text = Strings.Settings;
        _quitItem.Text = Strings.Quit;

        bool isBtConnected = _lastSnapshot?.IsBluetoothConnected == true || _lastAudioStatus.IsBoundDeviceAudioActive;

        if (_lastSnapshot is null)
        {
            string fallbackTitle = string.IsNullOrWhiteSpace(_settings.BoundDeviceName)
                ? Strings.AppTitle
                : _settings.BoundDeviceName;
            _headerItem.Text = $"{fallbackTitle} — {(isBtConnected ? Strings.Connected : Strings.Disconnected)}";
        }
        else
        {
            string left = _lastSnapshot.Left.IsAvailable ? $"{_lastSnapshot.Left.Percentage}%" : "--";
            string right = _lastSnapshot.Right.IsAvailable ? $"{_lastSnapshot.Right.Percentage}%" : "--";
            string kase = _lastSnapshot.Case.IsAvailable ? $"{_lastSnapshot.Case.Percentage}%" : "--";

            _headerItem.Text = _lastSnapshot.Model.HasChargingCase()
                ? $"{_lastSnapshot.DisplayName} ({Strings.Left[0]}:{left} {Strings.Right[0]}:{right} {Strings.Case[0]}:{kase})"
                : $"{_lastSnapshot.DisplayName} ({left})";
        }

        if (_settings.BoundDeviceAddress == 0)
        {
            _connectItem.Text = Strings.BindDeviceHint;
            _connectItem.Enabled = false;
        }
        else
        {
            _connectItem.Enabled = true;
            _connectItem.Text = isBtConnected ? Strings.Disconnect : Strings.Connect;
        }

        AudioBannerState bannerState = _lastAudioStatus.ResolveBannerState(isBtConnected, _settings.BoundDeviceAddress);

        _switchOutputItem.Text = Strings.SwitchAudioToAirPods;
        _switchOutputItem.Visible = bannerState == AudioBannerState.ConnectedOutputElsewhere &&
                                    !string.IsNullOrEmpty(_lastAudioStatus.PreferredA2dpOutputId);

        _audioStatusItem.Text = bannerState switch
        {
            AudioBannerState.HfpWarning => $"⚠ {Strings.AudioHfpWarning}",
            AudioBannerState.StereoActive => $"✓ {Strings.AudioStereoOk}",
            AudioBannerState.ConnectedOutputElsewhere => $"• {Strings.AudioOutputElsewhere}",
            _ => $"• {Strings.AudioDisconnected}"
        };

        _autoHfpItem.Text = Strings.HfpAutoGuardTitle;
        _autoHfpItem.Checked = _settings.AutoPreventHfp;
        _autoHfpItem.Visible = _lastAudioStatus.AlternativeMicrophones.Count > 0;

        bool hasHandsfree = _handsfreeState is HandsfreeServiceState.Enabled or HandsfreeServiceState.Disabled;
        _handsfreeItem.Visible = hasHandsfree;
        _handsfreeItem.Enabled = hasHandsfree;
        _handsfreeItem.Checked = _handsfreeState == HandsfreeServiceState.Disabled;
        _handsfreeItem.Text = _handsfreeState == HandsfreeServiceState.Disabled
            ? Strings.TrayHandsfreeDisabled
            : Strings.TrayHandsfreeEnabled;

        ClearAndDisposeDropDownItems(_switchDeviceItem);
        var deviceMenuList = new List<SavedDeviceProfile>();
        var seenDeviceAddr = new HashSet<ulong>();
        foreach (SavedDeviceProfile d in _availableDevices)
        {
            if (d.Address != 0 && seenDeviceAddr.Add(d.Address))
            {
                deviceMenuList.Add(d);
            }
        }
        foreach (SavedDeviceProfile d in _settings.RecentDevices)
        {
            if (d.Address != 0 && seenDeviceAddr.Add(d.Address))
            {
                deviceMenuList.Add(d);
            }
        }

        _switchDeviceItem.Text = Strings.TraySwitchDevice;
        _switchDeviceItem.Visible = deviceMenuList.Count >= 2 ||
                                    (_settings.BoundDeviceAddress == 0 && deviceMenuList.Count >= 1);
        foreach (SavedDeviceProfile dev in deviceMenuList)
        {
            string label = string.IsNullOrWhiteSpace(dev.Name) ? $"0x{dev.Address:X12}" : dev.Name;
            var devItem = new Forms.ToolStripMenuItem(label)
            {
                Checked = dev.Address == _settings.BoundDeviceAddress
            };
            SavedDeviceProfile captured = dev;
            devItem.Click += (_, _) => SwitchDeviceRequested?.Invoke(this, captured);
            _switchDeviceItem.DropDownItems.Add(devItem);
        }

        ClearAndDisposeDropDownItems(_switchMicItem);

        _switchMicItem.Text = Strings.SwitchToPcMic;
        _switchMicItem.Visible = _lastAudioStatus.AlternativeMicrophones.Count > 0;

        foreach (AudioDeviceInfo mic in _lastAudioStatus.AlternativeMicrophones)
        {
            var item = new Forms.ToolStripMenuItem(mic.Name)
            {
                Checked = mic.IsDefault
            };
            string micId = mic.Id;
            item.Click += (_, _) => SwitchMicrophoneRequested?.Invoke(this, micId);
            _switchMicItem.DropDownItems.Add(item);
        }
    }

    private static void ClearAndDisposeDropDownItems(Forms.ToolStripDropDownItem parent)
    {
        if (parent.DropDownItems.Count == 0)
        {
            return;
        }

        var snapshot = new Forms.ToolStripItem[parent.DropDownItems.Count];
        parent.DropDownItems.CopyTo(snapshot, 0);
        parent.DropDownItems.Clear();
        foreach (Forms.ToolStripItem item in snapshot)
        {
            item.Dispose();
        }
    }

    public void ShowBalloon(string title, string message, bool warning = false)
    {
        if (_disposed)
        {
            return;
        }
        _notifyIcon.ShowBalloonTip(
            4000,
            title,
            message,
            warning ? Forms.ToolTipIcon.Warning : Forms.ToolTipIcon.Info);
    }

    private void ApplyMenuTheme(bool dark, bool force = false)
    {
        if (!force && _appliedDarkMenu == dark)
        {
            return;
        }

        _appliedDarkMenu = dark;
        _menu.Renderer = new ThemedMenuRenderer(dark);
        _menu.BackColor = dark ? Drawing.Color.FromArgb(0x22, 0x25, 0x2E) : Drawing.Color.FromArgb(0xFF, 0xFF, 0xFF);
        _menu.ForeColor = dark ? Drawing.Color.FromArgb(0xF3, 0xF5, 0xF8) : Drawing.Color.FromArgb(0x15, 0x19, 0x22);
    }

    private void RedrawIcon()
    {
        int? badgePercent = null;
        int? minPod = _lastSnapshot?.MinimumPodBattery;

        if (minPod is int pct)
        {
            badgePercent = _settings.TrayBatteryStyle switch
            {
                TrayBatteryStyle.PercentageWhenConnected => pct,
                TrayBatteryStyle.PercentageWhenLow when pct <= _settings.LowBatteryThreshold => pct,
                _ => null
            };
        }

        if (_currentIcon is not null &&
            badgePercent == _lastRenderedBadgePercent &&
            _isDarkTheme == _lastRenderedDarkTheme)
        {
            return;
        }

        _lastRenderedBadgePercent = badgePercent;
        _lastRenderedDarkTheme = _isDarkTheme;

        Drawing.Icon nextIcon = TrayIconRenderer.CreateIcon(badgePercent, _isDarkTheme);
        Drawing.Icon? oldIcon = _currentIcon;
        _currentIcon = nextIcon;
        _notifyIcon.Icon = nextIcon;
        oldIcon?.Dispose();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;

        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _menu.Dispose();
        _currentIcon?.Dispose();
    }
}
