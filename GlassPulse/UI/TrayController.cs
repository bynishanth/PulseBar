using System.Drawing.Drawing2D;
using GlassPulse.Models;
using GlassPulse.Services;

namespace GlassPulse.UI;

public sealed class TrayController : IDisposable
{
    private readonly ConfigService _configService;
    private readonly HudForm _hudForm;
    private readonly NotifyIcon _notifyIcon;
    private readonly ContextMenuStrip _menu;
    private readonly Icon _trayIcon;

    private ToolStripMenuItem _pillItem = null!;
    private ToolStripMenuItem _cardItem = null!;
    private ToolStripMenuItem _opacity30 = null!;
    private ToolStripMenuItem _opacity50 = null!;
    private ToolStripMenuItem _opacity70 = null!;
    private ToolStripMenuItem _opacity85 = null!;
    private ToolStripMenuItem _rate1s = null!;
    private ToolStripMenuItem _rate2s = null!;
    private ToolStripMenuItem _rate3s = null!;
    private ToolStripMenuItem _rate5s = null!;
    private ToolStripMenuItem _alwaysOnTopItem = null!;
    private ToolStripMenuItem _pinDesktopItem = null!;
    private ToolStripMenuItem _clickThroughItem = null!;
    private ToolStripMenuItem _hoverPeekItem = null!;
    private ToolStripMenuItem _dgpuProtectItem = null!;
    private ToolStripMenuItem _cpuItem = null!;
    private ToolStripMenuItem _ramItem = null!;
    private ToolStripMenuItem _gpuItem = null!;
    private ToolStripMenuItem _netItem = null!;
    private ToolStripMenuItem _batteryItem = null!;
    private ToolStripMenuItem _startOnBootItem = null!;
    private ToolStripMenuItem _visibilityItem = null!;

    public TrayController(ConfigService configService, HudForm hudForm)
    {
        _configService = configService;
        _hudForm = hudForm;

        _trayIcon = CreateGlassPulseIcon();
        _menu = BuildMenu();

        _notifyIcon = new NotifyIcon
        {
            Icon = _trayIcon,
            Text = "GlassPulse System Monitor",
            ContextMenuStrip = _menu,
            Visible = true
        };

        _notifyIcon.DoubleClick += (_, _) => _hudForm.ToggleVisibility();
        _hudForm.StateChanged += SyncCheckedStates;
        SyncCheckedStates();
    }

    private ContextMenuStrip BuildMenu()
    {
        var menu = new ContextMenuStrip();

        _visibilityItem = new ToolStripMenuItem("Show / Hide (Ctrl+Shift+H)", null, (_, _) => _hudForm.ToggleVisibility());
        menu.Items.Add(_visibilityItem);
        menu.Items.Add(new ToolStripSeparator());

        // Layout
        var layoutMenu = new ToolStripMenuItem("Layout");
        _pillItem = new ToolStripMenuItem("Horizontal Pill", null, (_, _) => SetLayout(LayoutMode.HorizontalPill));
        _cardItem = new ToolStripMenuItem("Vertical Card", null, (_, _) => SetLayout(LayoutMode.VerticalCard));
        layoutMenu.DropDownItems.AddRange(new ToolStripItem[] { _pillItem, _cardItem });
        menu.Items.Add(layoutMenu);

        // Opacity presets
        var opacityMenu = new ToolStripMenuItem("Opacity");
        _opacity30 = new ToolStripMenuItem("30%", null, (_, _) => SetOpacity(30));
        _opacity50 = new ToolStripMenuItem("50%", null, (_, _) => SetOpacity(50));
        _opacity70 = new ToolStripMenuItem("70%", null, (_, _) => SetOpacity(70));
        _opacity85 = new ToolStripMenuItem("85%", null, (_, _) => SetOpacity(85));
        opacityMenu.DropDownItems.AddRange(new ToolStripItem[] { _opacity30, _opacity50, _opacity70, _opacity85 });
        menu.Items.Add(opacityMenu);

        // Polling Rate
        var rateMenu = new ToolStripMenuItem("Polling Rate");
        _rate1s = new ToolStripMenuItem("1s", null, (_, _) => SetPollingRate(1000));
        _rate2s = new ToolStripMenuItem("2s (Default)", null, (_, _) => SetPollingRate(2000));
        _rate3s = new ToolStripMenuItem("3s", null, (_, _) => SetPollingRate(3000));
        _rate5s = new ToolStripMenuItem("5s", null, (_, _) => SetPollingRate(5000));
        rateMenu.DropDownItems.AddRange(new ToolStripItem[] { _rate1s, _rate2s, _rate3s, _rate5s });
        menu.Items.Add(rateMenu);

        menu.Items.Add(new ToolStripSeparator());

        // Window behavior
        _alwaysOnTopItem = new ToolStripMenuItem("Always on Top", null, (_, _) =>
        {
            _configService.Current.AlwaysOnTop = !_configService.Current.AlwaysOnTop;
            if (_configService.Current.AlwaysOnTop) _configService.Current.PinToDesktopLayer = false;
            SaveAndRefresh();
        });

        _pinDesktopItem = new ToolStripMenuItem("Pin to Desktop Layer", null, (_, _) =>
        {
            _configService.Current.PinToDesktopLayer = !_configService.Current.PinToDesktopLayer;
            if (_configService.Current.PinToDesktopLayer) _configService.Current.AlwaysOnTop = false;
            SaveAndRefresh();
        });

        _clickThroughItem = new ToolStripMenuItem("Lock & Click-Through (Ctrl+Shift+L)", null, (_, _) => _hudForm.ToggleLockAndClickThrough());

        _hoverPeekItem = new ToolStripMenuItem("Hover-to-Peek Details", null, (_, _) =>
        {
            _configService.Current.HoverToPeek = !_configService.Current.HoverToPeek;
            SaveAndRefresh();
        });

        _dgpuProtectItem = new ToolStripMenuItem("dGPU Sleep Protection (Battery)", null, (_, _) =>
        {
            _configService.Current.ProtectDiscreteGpuOnBattery = !_configService.Current.ProtectDiscreteGpuOnBattery;
            SaveAndRefresh();
        });

        menu.Items.AddRange(new ToolStripItem[]
        {
            _alwaysOnTopItem,
            _pinDesktopItem,
            _clickThroughItem,
            _hoverPeekItem,
            _dgpuProtectItem
        });

        // Metrics toggles
        var metricsMenu = new ToolStripMenuItem("Metrics");
        _cpuItem = new ToolStripMenuItem("CPU", null, (_, _) => ToggleMetric(c => c.ShowCpu = !c.ShowCpu));
        _ramItem = new ToolStripMenuItem("RAM", null, (_, _) => ToggleMetric(c => c.ShowRam = !c.ShowRam));
        _gpuItem = new ToolStripMenuItem("GPU", null, (_, _) => ToggleMetric(c => c.ShowGpu = !c.ShowGpu));
        _netItem = new ToolStripMenuItem("Network", null, (_, _) => ToggleMetric(c => c.ShowNet = !c.ShowNet));
        _batteryItem = new ToolStripMenuItem("Battery", null, (_, _) => ToggleMetric(c => c.ShowBattery = !c.ShowBattery));
        metricsMenu.DropDownItems.AddRange(new ToolStripItem[] { _cpuItem, _ramItem, _gpuItem, _netItem, _batteryItem });
        menu.Items.Add(metricsMenu);

        menu.Items.Add(new ToolStripSeparator());

        _startOnBootItem = new ToolStripMenuItem("Start Automatically on Windows Boot", null, (_, _) => ToggleStartOnBoot());
        menu.Items.Add(_startOnBootItem);

        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("Exit", null, (_, _) => Application.Exit()));

        return menu;
    }

    private void SetLayout(LayoutMode mode)
    {
        _configService.Current.Layout = mode;
        SaveAndRefresh();
    }

    private void SetOpacity(int percent)
    {
        _configService.Current.OpacityPercent = percent;
        SaveAndRefresh();
    }

    private void SetPollingRate(int ms)
    {
        _configService.Current.PollingIntervalMs = ms;
        SaveAndRefresh();
    }

    private void ToggleMetric(Action<AppConfig> toggle)
    {
        toggle(_configService.Current);
        SaveAndRefresh();
    }

    private void ToggleStartOnBoot()
    {
        bool enable = !_configService.Current.StartOnBoot;
        bool ok = enable
            ? StartupTaskService.Enable(out string? err)
            : StartupTaskService.Disable(out err);

        if (ok)
        {
            _configService.Current.StartOnBoot = enable;
            _configService.Save();
        }
        else
        {
            _notifyIcon.ShowBalloonTip(
                3500,
                "GlassPulse Startup",
                err ?? "Failed to update Windows Task Scheduler.",
                ToolTipIcon.Warning);
        }

        SyncCheckedStates();
    }

    private void SaveAndRefresh()
    {
        _configService.Save();
        _hudForm.ApplyConfigChanges();
        SyncCheckedStates();
    }

    private void SyncCheckedStates()
    {
        var cfg = _configService.Current;
        _visibilityItem.Checked = _hudForm.Visible;
        _pillItem.Checked = cfg.Layout == LayoutMode.HorizontalPill;
        _cardItem.Checked = cfg.Layout == LayoutMode.VerticalCard;

        _opacity30.Checked = cfg.OpacityPercent == 30;
        _opacity50.Checked = cfg.OpacityPercent == 50;
        _opacity70.Checked = cfg.OpacityPercent == 70;
        _opacity85.Checked = cfg.OpacityPercent == 85;

        _rate1s.Checked = cfg.PollingIntervalMs == 1000;
        _rate2s.Checked = cfg.PollingIntervalMs == 2000;
        _rate3s.Checked = cfg.PollingIntervalMs == 3000;
        _rate5s.Checked = cfg.PollingIntervalMs == 5000;

        _alwaysOnTopItem.Checked = cfg.AlwaysOnTop;
        _pinDesktopItem.Checked = cfg.PinToDesktopLayer;
        _clickThroughItem.Checked = cfg.ClickThrough;
        _hoverPeekItem.Checked = cfg.HoverToPeek;
        _dgpuProtectItem.Checked = cfg.ProtectDiscreteGpuOnBattery;

        _cpuItem.Checked = cfg.ShowCpu;
        _ramItem.Checked = cfg.ShowRam;
        _gpuItem.Checked = cfg.ShowGpu;
        _netItem.Checked = cfg.ShowNet;
        _batteryItem.Checked = cfg.ShowBattery;

        _startOnBootItem.Checked = cfg.StartOnBoot || StartupTaskService.IsEnabled();
    }

    private static Icon CreateGlassPulseIcon()
    {
        using var bmp = new Bitmap(16, 16);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);

            using var bg = new SolidBrush(Color.FromArgb(24, 30, 42));
            using var pen = new Pen(Color.FromArgb(100, 210, 255), 1.5f);
            g.FillEllipse(bg, 1, 1, 14, 14);
            g.DrawEllipse(pen, 1, 1, 14, 14);

            // Pulse waveform line
            g.DrawLines(pen, new[]
            {
                new PointF(3, 8.5f),
                new PointF(5.5f, 8.5f),
                new PointF(7, 4.5f),
                new PointF(9, 11.5f),
                new PointF(10.5f, 8.5f),
                new PointF(13, 8.5f)
            });
        }

        IntPtr hIcon = bmp.GetHicon();
        return Icon.FromHandle(hIcon);
    }

    public void Dispose()
    {
        _hudForm.StateChanged -= SyncCheckedStates;
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _menu.Dispose();
        _trayIcon.Dispose();
    }
}
