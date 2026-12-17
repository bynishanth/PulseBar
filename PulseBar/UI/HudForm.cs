using System.Drawing.Drawing2D;
using System.Drawing.Text;
using PulseBar.Models;
using PulseBar.Sensors;
using PulseBar.Services;
using Microsoft.Win32;

namespace PulseBar.UI;

public sealed class HudForm : Form
{
    private const int CornerRadius = 10;
    private const int SnapDistancePx = 14;
    private const int HoverPeekDelayMs = 620;

    private readonly ConfigService _configService;
    private readonly HardwareTelemetryService _telemetryService;
    private readonly HotkeyService _hotkeyService;

    private readonly System.Windows.Forms.Timer _pollTimer;
    private readonly System.Windows.Forms.Timer _hoverTimer;

    private TelemetrySnapshot _snapshot;
    private TelemetrySnapshot _prevSnapshot;
    private bool _hasSampled;

    private bool _isSessionLocked;
    private bool _isPausedForFullscreen;
    private bool _userHidden;
    private bool _isHoverExpanded;
    private bool _didInitialTrim;
    private bool _isDragging;
    private Point _dragStartMouse;
    private Point _dragStartForm;

    // Cached GDI+ resources (zero per-paint allocations)
    private readonly Font _mainFont;
    private readonly Font _badgeFont;
    private readonly Font _smallFont;
    private readonly SolidBrush _labelBrush = new(Color.FromArgb(148, 178, 212));
    private readonly SolidBrush _normalTextBrush = new(Color.FromArgb(245, 248, 255));
    private readonly SolidBrush _cyanBrush = new(Color.FromArgb(95, 215, 255));
    private readonly SolidBrush _amberBrush = new(Color.FromArgb(255, 185, 75));
    private readonly SolidBrush _coralBrush = new(Color.FromArgb(255, 95, 112));
    private readonly SolidBrush _mutedBrush = new(Color.FromArgb(150, 165, 182));
    private readonly SolidBrush _trackBrush = new(Color.FromArgb(42, 255, 255, 255));
    private readonly Pen _borderPen = new(Color.FromArgb(90, 255, 255, 255), 1f);
    private readonly Pen _specularRimPen = new(Color.FromArgb(155, 255, 255, 255), 1f);
    private readonly Pen _dividerPen = new(Color.FromArgb(50, 255, 255, 255), 1f);
    private readonly StringFormat _typoFormat = new(StringFormat.GenericTypographic)
    {
        FormatFlags = StringFormatFlags.MeasureTrailingSpaces
    };

    public event Action? StateChanged;

    public HudForm(
        ConfigService configService,
        HardwareTelemetryService telemetryService,
        HotkeyService hotkeyService)
    {
        _configService = configService;
        _telemetryService = telemetryService;
        _hotkeyService = hotkeyService;

        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        BackColor = Color.Black;
        ForeColor = Color.White;
        DoubleBuffered = true;

        SetStyle(
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.UserPaint |
            ControlStyles.ResizeRedraw,
            true);

        _mainFont = CreateMonospaceFont(9.0f, FontStyle.Regular);
        _badgeFont = new Font("Segoe UI", 7.75f, FontStyle.Bold, GraphicsUnit.Point);
        _smallFont = CreateMonospaceFont(8.0f, FontStyle.Regular);

        _pollTimer = new System.Windows.Forms.Timer
        {
            Interval = _configService.Current.PollingIntervalMs
        };
        _pollTimer.Tick += OnPollTick;

        _hoverTimer = new System.Windows.Forms.Timer
        {
            Interval = HoverPeekDelayMs
        };
        _hoverTimer.Tick += OnHoverTimerTick;

        SystemEvents.SessionSwitch += OnSessionSwitch;
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;

        RecalculateWindowSize();
        RestoreWindowPosition();
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= Win32Interop.WS_EX_TOOLWINDOW | Win32Interop.WS_EX_NOACTIVATE;
            if (_configService?.Current.ClickThrough == true)
            {
                cp.ExStyle |= Win32Interop.WS_EX_TRANSPARENT;
            }
            return cp;
        }
    }

    protected override bool ShowWithoutActivation => true;

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ApplyVisualAndWindowModes();
        _hotkeyService.RegisterAll(
            Handle,
            _configService.Current.LockHotkey,
            _configService.Current.ToggleVisibilityHotkey);

        SampleAndUpdate(forceInvalidate: true);
        _pollTimer.Start();
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == Win32Interop.WM_NCHITTEST && _configService.Current.ClickThrough)
        {
            m.Result = new IntPtr(Win32Interop.HTTRANSPARENT);
            return;
        }

        if (m.Msg == Win32Interop.WM_HOTKEY)
        {
            int id = m.WParam.ToInt32();
            if (id == HotkeyService.HotkeyLockId)
            {
                ToggleLockAndClickThrough();
                return;
            }
            if (id == HotkeyService.HotkeyVisibilityId)
            {
                ToggleVisibility();
                return;
            }
        }

        base.WndProc(ref m);
    }

    public void ApplyConfigChanges()
    {
        RecalculateWindowSize();
        EnsureOnScreen();
        ApplyVisualAndWindowModes();
        UpdatePollingInterval();
        Invalidate();
    }

    public void ToggleLockAndClickThrough()
    {
        _configService.Current.ClickThrough = !_configService.Current.ClickThrough;
        if (_configService.Current.ClickThrough && _isHoverExpanded)
        {
            _isHoverExpanded = false;
            _hoverTimer.Stop();
            RecalculateWindowSize();
        }
        _configService.Save();
        ApplyVisualAndWindowModes();
        Invalidate();
        StateChanged?.Invoke();
    }

    public void ToggleVisibility()
    {
        if (Visible || _isPausedForFullscreen)
        {
            _userHidden = true;
            _isPausedForFullscreen = false;
            Hide();
            _pollTimer.Stop();
        }
        else
        {
            _userHidden = false;
            Show();
            ApplyVisualAndWindowModes();
            if (!_isSessionLocked)
            {
                SampleAndUpdate(forceInvalidate: true);
                _pollTimer.Start();
            }
        }
        StateChanged?.Invoke();
    }

    private void ApplyVisualAndWindowModes()
    {
        if (!IsHandleCreated) return;

        var cfg = _configService.Current;
        Win32Interop.SetClickThrough(Handle, cfg.ClickThrough);
        Win32Interop.SetZOrder(Handle, cfg.AlwaysOnTop, cfg.PinToDesktopLayer);
        Win32Interop.EnableAcrylicBlur(Handle, cfg.OpacityPercent);
        Win32Interop.EnableRoundedCorners(Handle, Width, Height, CornerRadius);
    }

    private void OnPollTick(object? sender, EventArgs e)
    {
        if (_isSessionLocked || _userHidden) return;

        bool fullscreen = IsHandleCreated && Win32Interop.IsFullscreenAppActive(Handle);
        if (fullscreen)
        {
            if (!_isPausedForFullscreen)
            {
                _isPausedForFullscreen = true;
                if (Visible) Hide();
            }
            return;
        }

        if (_isPausedForFullscreen)
        {
            _isPausedForFullscreen = false;
            Show();
            ApplyVisualAndWindowModes();
            SampleAndUpdate(forceInvalidate: true);
            return;
        }

        if (!Visible) return;
        SampleAndUpdate(forceInvalidate: false);
    }

    private void SampleAndUpdate(bool forceInvalidate)
    {
        var cfg = _configService.Current;
        _telemetryService.Sample(
            ref _snapshot,
            includePeekDetails: _isHoverExpanded && cfg.HoverToPeek && !cfg.ClickThrough,
            protectDiscreteGpuOnBattery: cfg.ProtectDiscreteGpuOnBattery);

        UpdatePollingInterval();

        if (forceInvalidate || !_hasSampled || !_snapshot.DisplayEquals(_prevSnapshot))
        {
            _prevSnapshot = _snapshot;
            _hasSampled = true;
            Invalidate();
        }

        if (!_didInitialTrim && _hasSampled)
        {
            _didInitialTrim = true;
            Win32Interop.TrimWorkingSet();
        }
    }

    private void UpdatePollingInterval()
    {
        var cfg = _configService.Current;
        int desired = (!_snapshot.BatteryOnAc && _snapshot.BatteryPresent)
            ? Math.Max(cfg.PollingIntervalMs, cfg.BatteryPollingIntervalMs)
            : cfg.PollingIntervalMs;

        if (_pollTimer.Interval != desired)
        {
            _pollTimer.Interval = desired;
        }
    }

    private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
    {
        if (e.Reason == SessionSwitchReason.SessionLock)
        {
            _isSessionLocked = true;
            _pollTimer.Stop();
            _hoverTimer.Stop();
        }
        else if (e.Reason == SessionSwitchReason.SessionUnlock)
        {
            _isSessionLocked = false;
            if (Visible)
            {
                SampleAndUpdate(forceInvalidate: true);
                _pollTimer.Start();
            }
        }
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        EnsureOnScreen();
    }

    #region Mouse Dragging, Edge Snapping & Hover-to-Peek

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        if (_configService.Current.HoverToPeek && !_configService.Current.ClickThrough && !_isHoverExpanded)
        {
            _hoverTimer.Stop();
            _hoverTimer.Start();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _hoverTimer.Stop();
        if (_isHoverExpanded)
        {
            _isHoverExpanded = false;
            NativeTelemetryFallback.ClearProcessCache();
            RecalculateWindowSize();
            EnsureOnScreen();
            Win32Interop.EnableRoundedCorners(Handle, Width, Height, CornerRadius);
            Invalidate();
        }
    }

    private void OnHoverTimerTick(object? sender, EventArgs e)
    {
        _hoverTimer.Stop();
        if (!_configService.Current.HoverToPeek || _configService.Current.ClickThrough || _isDragging)
        {
            return;
        }

        _isHoverExpanded = true;
        RecalculateWindowSize();
        EnsureOnScreen();
        Win32Interop.EnableRoundedCorners(Handle, Width, Height, CornerRadius);
        SampleAndUpdate(forceInvalidate: true);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left && !_configService.Current.ClickThrough)
        {
            _isDragging = true;
            _hoverTimer.Stop();
            _dragStartMouse = Cursor.Position;
            _dragStartForm = Location;
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_isDragging) return;

        Point current = Cursor.Position;
        int newX = _dragStartForm.X + (current.X - _dragStartMouse.X);
        int newY = _dragStartForm.Y + (current.Y - _dragStartMouse.Y);

        var area = Screen.FromPoint(current).WorkingArea;

        if (Math.Abs(newX - area.Left) <= SnapDistancePx) newX = area.Left + 6;
        else if (Math.Abs((newX + Width) - area.Right) <= SnapDistancePx) newX = area.Right - Width - 6;

        if (Math.Abs(newY - area.Top) <= SnapDistancePx) newY = area.Top + 6;
        else if (Math.Abs((newY + Height) - area.Bottom) <= SnapDistancePx) newY = area.Bottom - Height - 6;

        Location = new Point(newX, newY);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (_isDragging && e.Button == MouseButtons.Left)
        {
            _isDragging = false;
            EnsureOnScreen();
            _configService.Current.WindowX = Location.X;
            _configService.Current.WindowY = Location.Y;
            _configService.Save();
        }
    }

    private void RestoreWindowPosition()
    {
        var cfg = _configService.Current;
        if (cfg.WindowX.HasValue && cfg.WindowY.HasValue)
        {
            Location = new Point(cfg.WindowX.Value, cfg.WindowY.Value);
            EnsureOnScreen();
        }
        else
        {
            var area = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1920, 1080);
            int x = cfg.Layout == LayoutMode.HorizontalPill
                ? area.Left + (area.Width - Width) / 2
                : area.Right - Width - 16;
            int y = cfg.Layout == LayoutMode.HorizontalPill
                ? area.Top + 8
                : area.Top + 16;
            Location = new Point(x, y);
        }
    }

    private void EnsureOnScreen()
    {
        var bounds = new Rectangle(Location, Size);
        Screen? target = null;

        foreach (Screen s in Screen.AllScreens)
        {
            if (s.WorkingArea.IntersectsWith(bounds))
            {
                target = s;
                break;
            }
        }

        target ??= Screen.PrimaryScreen ?? Screen.AllScreens[0];
        Rectangle area = target.WorkingArea;

        int x = Math.Clamp(Location.X, area.Left, Math.Max(area.Left, area.Right - Width));
        int y = Math.Clamp(Location.Y, area.Top, Math.Max(area.Top, area.Bottom - Height));
        if (Location.X != x || Location.Y != y)
        {
            Location = new Point(x, y);
        }
    }

    #endregion

    #region Layout Sizing & GDI+ Rendering

    private void RecalculateWindowSize()
    {
        var cfg = _configService.Current;
        int w, h;

        if (cfg.Layout == LayoutMode.HorizontalPill)
        {
            w = 820;
            h = _isHoverExpanded ? 96 : 36;
        }
        else
        {
            w = 312;
            int rows = 0;
            if (cfg.ShowCpu) rows++;
            if (cfg.ShowRam) rows++;
            if (cfg.ShowGpu) rows++;
            if (cfg.ShowNet) rows++;
            if (cfg.ShowBattery) rows++;
            rows = Math.Max(rows, 1);

            h = 18 + rows * 25;
            if (_isHoverExpanded)
            {
                h += 62;
            }
        }

        if (Width != w || Height != h)
        {
            Size = new Size(w, h);
            if (IsHandleCreated)
            {
                Win32Interop.EnableRoundedCorners(Handle, w, h, CornerRadius);
            }
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

        // Color.Black (0,0,0) becomes true transparent glass under DwmExtendFrameIntoClientArea(-1).
        // Do NOT FillRectangle over it in GDI+, or pixels become non-zero RGB and turn opaque!
        g.Clear(Color.Black);

        DrawRoundedBorder(g, new Rectangle(0, 0, Width - 1, Height - 1), 8);
        using (var topArc = new GraphicsPath())
        {
            int d = 16;
            topArc.AddArc(1, 1, d, d, 195, 75);
            topArc.AddLine(1 + 8, 1, Width - 1 - 8, 1);
            topArc.AddArc(Width - 1 - d, 1, d, d, 270, 75);
            g.DrawPath(_specularRimPen, topArc);
        }

        var cfg = _configService.Current;
        if (cfg.Layout == LayoutMode.HorizontalPill)
        {
            PaintHorizontalPill(g, cfg);
        }
        else
        {
            PaintVerticalCard(g, cfg);
        }
    }

    private void DrawRoundedBorder(Graphics g, Rectangle rect, int radius)
    {
        int d = radius * 2;
        using var path = new GraphicsPath();
        path.AddArc(rect.X, rect.Y, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        g.DrawPath(_borderPen, path);
    }

    private void PaintHorizontalPill(Graphics g, AppConfig cfg)
    {
        float x = 13f;
        const float y = 7f;
        const float barY = 27f;
        const float gap = 14f;
        bool drewAny = false;

        if (cfg.ShowCpu)
        {
            float segStart = x;
            DrawThermalDot(g, x, y + 5f, _snapshot.CpuTempCelsius, _snapshot.CpuUsagePercent);
            x += 11f;
            string tempStr = _snapshot.CpuTempCelsius.HasValue ? $"{_snapshot.CpuTempCelsius.Value,2}\u00B0" : "--\u00B0";
            string val = $"{_snapshot.CpuUsagePercent,2}% {tempStr} {_snapshot.CpuClockGhz:0.0}G";
            SolidBrush cpuBrush = GetThermalBrush(_snapshot.CpuTempCelsius, _snapshot.CpuUsagePercent);
            x = DrawMetricText(g, "CPU", val, x, y, cpuBrush);
            DrawMicroBar(g, segStart, barY, x - segStart, _snapshot.CpuUsagePercent, cpuBrush == _normalTextBrush ? _cyanBrush : cpuBrush);
            drewAny = true;
        }

        if (cfg.ShowRam)
        {
            if (drewAny)
            {
                x += gap * 0.5f;
                DrawVerticalDivider(g, x, 8f, 28f);
                x += gap * 0.5f;
            }
            float segStart = x;
            double usedGb = _snapshot.RamUsedTenthsGb / 10.0;
            double totalGb = _snapshot.RamTotalTenthsGb / 10.0;
            string val = $"{usedGb:0.0}/{totalGb:0}G {_snapshot.RamUsagePercent,2}%";
            x = DrawMetricText(g, "RAM", val, x, y, _normalTextBrush);
            SolidBrush ramBrush = _snapshot.RamUsagePercent >= 88 ? _coralBrush : (_snapshot.RamUsagePercent >= 75 ? _amberBrush : _cyanBrush);
            DrawMicroBar(g, segStart, barY, x - segStart, _snapshot.RamUsagePercent, ramBrush);
            drewAny = true;
        }

        if (cfg.ShowGpu)
        {
            if (drewAny)
            {
                x += gap * 0.5f;
                DrawVerticalDivider(g, x, 8f, 28f);
                x += gap * 0.5f;
            }
            float segStart = x;
            if (_snapshot.GpuSleeping)
            {
                x = DrawMetricText(g, "GPU", "SLEEP", x, y, _mutedBrush);
            }
            else if (_snapshot.GpuUsagePercent.HasValue || _snapshot.GpuTempCelsius.HasValue)
            {
                DrawThermalDot(g, x, y + 5f, _snapshot.GpuTempCelsius, _snapshot.GpuUsagePercent ?? 0);
                x += 11f;
                string usageStr = _snapshot.GpuUsagePercent.HasValue ? $"{_snapshot.GpuUsagePercent.Value,2}%" : "--%";
                string tempStr = _snapshot.GpuTempCelsius.HasValue ? $"{_snapshot.GpuTempCelsius.Value,2}\u00B0" : "--\u00B0";
                string vramStr = (_snapshot.GpuVramUsedTenthsGb.HasValue && _snapshot.GpuVramTotalTenthsGb.HasValue)
                    ? $" {_snapshot.GpuVramUsedTenthsGb.Value / 10.0:0.0}/{_snapshot.GpuVramTotalTenthsGb.Value / 10.0:0}G"
                    : string.Empty;
                SolidBrush gpuBrush = GetThermalBrush(_snapshot.GpuTempCelsius, _snapshot.GpuUsagePercent ?? 0);
                x = DrawMetricText(g, "GPU", $"{usageStr} {tempStr}{vramStr}", x, y, gpuBrush);
                DrawMicroBar(g, segStart, barY, x - segStart, _snapshot.GpuUsagePercent ?? 0, gpuBrush == _normalTextBrush ? _cyanBrush : gpuBrush);
            }
            else
            {
                x = DrawMetricText(g, "GPU", "N/A", x, y, _mutedBrush);
            }
            drewAny = true;
        }

        if (cfg.ShowNet)
        {
            if (drewAny)
            {
                x += gap * 0.5f;
                DrawVerticalDivider(g, x, 8f, 28f);
                x += gap * 0.5f;
            }
            string down = FormatSpeed(_snapshot.NetDownKbPerSec);
            string up = FormatSpeed(_snapshot.NetUpKbPerSec);
            x = DrawMetricText(g, "NET", $"\u2193{down} \u2191{up}", x, y, _cyanBrush);
            drewAny = true;
        }

        if (cfg.ShowBattery)
        {
            if (drewAny)
            {
                x += gap * 0.5f;
                DrawVerticalDivider(g, x, 8f, 28f);
                x += gap * 0.5f;
            }
            float segStart = x;
            x = DrawBatteryMetric(g, x, y);
            if (_snapshot.BatteryPresent)
            {
                SolidBrush batBarBrush = _snapshot.BatteryPercent <= 20 && !_snapshot.BatteryOnAc ? _coralBrush : _cyanBrush;
                DrawMicroBar(g, segStart, barY, x - segStart, _snapshot.BatteryPercent, batBarBrush);
            }
        }

        int desiredWidth = Math.Max(220, (int)Math.Ceiling(x + 13f));
        if (Math.Abs(Width - desiredWidth) > 2 && IsHandleCreated)
        {
            BeginInvoke(() =>
            {
                if (!IsDisposed && Width != desiredWidth)
                {
                    Width = desiredWidth;
                    EnsureOnScreen();
                    Win32Interop.EnableRoundedCorners(Handle, Width, Height, CornerRadius);
                    Invalidate();
                }
            });
        }

        if (_isHoverExpanded)
        {
            g.DrawLine(_dividerPen, 10f, 36f, Width - 10f, 36f);
            PaintPeekDetails(g, 13f, 42f);
        }
    }

    private void PaintVerticalCard(Graphics g, AppConfig cfg)
    {
        float y = 10f;
        const float x = 12f;
        float barWidth = Width - 24f;

        if (cfg.ShowCpu)
        {
            DrawThermalDot(g, x, y + 5f, _snapshot.CpuTempCelsius, _snapshot.CpuUsagePercent);
            string tempStr = _snapshot.CpuTempCelsius.HasValue ? $"{_snapshot.CpuTempCelsius.Value,2}\u00B0C" : "--\u00B0C";
            string val = $"{_snapshot.CpuUsagePercent,3}%  {tempStr}  {_snapshot.CpuClockGhz:0.00}GHz";
            SolidBrush cpuBrush = GetThermalBrush(_snapshot.CpuTempCelsius, _snapshot.CpuUsagePercent);
            DrawMetricText(g, "CPU", val, x + 11f, y, cpuBrush);
            DrawMicroBar(g, x, y + 19f, barWidth, _snapshot.CpuUsagePercent, cpuBrush == _normalTextBrush ? _cyanBrush : cpuBrush);
            y += 25f;
        }

        if (cfg.ShowRam)
        {
            double usedGb = _snapshot.RamUsedTenthsGb / 10.0;
            double totalGb = _snapshot.RamTotalTenthsGb / 10.0;
            string val = $"{usedGb,4:0.0}/{totalGb:0.0} GB  ({_snapshot.RamUsagePercent,2}%)";
            DrawMetricText(g, "RAM", val, x + 11f, y, _normalTextBrush);
            SolidBrush ramBrush = _snapshot.RamUsagePercent >= 88 ? _coralBrush : (_snapshot.RamUsagePercent >= 75 ? _amberBrush : _cyanBrush);
            DrawMicroBar(g, x, y + 19f, barWidth, _snapshot.RamUsagePercent, ramBrush);
            y += 25f;
        }

        if (cfg.ShowGpu)
        {
            if (_snapshot.GpuSleeping)
            {
                DrawMetricText(g, "GPU", "Sleeping (Battery Safe)", x + 11f, y, _mutedBrush);
            }
            else if (_snapshot.GpuUsagePercent.HasValue || _snapshot.GpuTempCelsius.HasValue)
            {
                DrawThermalDot(g, x, y + 5f, _snapshot.GpuTempCelsius, _snapshot.GpuUsagePercent ?? 0);
                string usageStr = _snapshot.GpuUsagePercent.HasValue ? $"{_snapshot.GpuUsagePercent.Value,3}%" : "--%";
                string tempStr = _snapshot.GpuTempCelsius.HasValue ? $"{_snapshot.GpuTempCelsius.Value,2}\u00B0C" : "--\u00B0C";
                string vramStr = (_snapshot.GpuVramUsedTenthsGb.HasValue && _snapshot.GpuVramTotalTenthsGb.HasValue)
                    ? $"  {_snapshot.GpuVramUsedTenthsGb.Value / 10.0:0.0}/{_snapshot.GpuVramTotalTenthsGb.Value / 10.0:0}G"
                    : string.Empty;
                SolidBrush gpuBrush = GetThermalBrush(_snapshot.GpuTempCelsius, _snapshot.GpuUsagePercent ?? 0);
                DrawMetricText(g, "GPU", $"{usageStr}  {tempStr}{vramStr}", x + 11f, y, gpuBrush);
                DrawMicroBar(g, x, y + 19f, barWidth, _snapshot.GpuUsagePercent ?? 0, gpuBrush == _normalTextBrush ? _cyanBrush : gpuBrush);
            }
            else
            {
                DrawMetricText(g, "GPU", "Unavailable", x + 11f, y, _mutedBrush);
            }
            y += 25f;
        }

        if (cfg.ShowNet)
        {
            string down = FormatSpeed(_snapshot.NetDownKbPerSec);
            string up = FormatSpeed(_snapshot.NetUpKbPerSec);
            DrawMetricText(g, "NET", $"\u2193{down}  \u2191{up}", x + 11f, y, _cyanBrush);
            y += 25f;
        }

        if (cfg.ShowBattery)
        {
            DrawBatteryMetric(g, x + 11f, y);
            if (_snapshot.BatteryPresent)
            {
                SolidBrush batBarBrush = _snapshot.BatteryPercent <= 20 && !_snapshot.BatteryOnAc ? _coralBrush : _cyanBrush;
                DrawMicroBar(g, x, y + 19f, barWidth, _snapshot.BatteryPercent, batBarBrush);
            }
            y += 25f;
        }

        if (_isHoverExpanded)
        {
            g.DrawLine(_dividerPen, 10f, y + 2f, Width - 10f, y + 2f);
            PaintPeekDetails(g, x, y + 7f);
        }
    }

    private void PaintPeekDetails(Graphics g, float x, float y)
    {
        string nvme = _snapshot.NvmeTempCelsius.HasValue ? $"NVMe: {_snapshot.NvmeTempCelsius.Value}\u00B0C" : "NVMe: --\u00B0C";
        g.DrawString(nvme, _smallFont, _cyanBrush, x, y);

        float procY = y + 14f;
        DrawProcessLine(g, x, procY, _snapshot.TopProcess1);
        DrawProcessLine(g, x, procY + 13f, _snapshot.TopProcess2);
        DrawProcessLine(g, x, procY + 26f, _snapshot.TopProcess3);
    }

    private void DrawProcessLine(Graphics g, float x, float y, ProcessMetric p)
    {
        if (string.IsNullOrEmpty(p.Name)) return;
        string name = p.Name.Length > 14 ? p.Name[..14] : p.Name;
        string line = $"{name,-14} {p.RamMb,5:0}MB {p.CpuPercent,4:0.0}%";
        g.DrawString(line, _smallFont, _normalTextBrush, x, y);
    }

    private float DrawBatteryMetric(Graphics g, float x, float y)
    {
        if (!_snapshot.BatteryPresent)
        {
            return DrawMetricText(g, "PWR", "AC", x, y, _normalTextBrush);
        }

        string state = _snapshot.BatteryCharging ? "+" : (_snapshot.BatteryOnAc ? "AC" : "");
        string watts = _snapshot.BatteryTenthsWatts.HasValue
            ? $" {_snapshot.BatteryTenthsWatts.Value / 10.0:0.0}W"
            : string.Empty;
        string eta = _snapshot.BatteryMinutesRemaining.HasValue
            ? $" {_snapshot.BatteryMinutesRemaining.Value / 60}h{_snapshot.BatteryMinutesRemaining.Value % 60:00}m"
            : string.Empty;

        SolidBrush brush = _snapshot.BatteryPercent <= 20 && !_snapshot.BatteryOnAc
            ? _coralBrush
            : _normalTextBrush;

        string sep = state.Length > 0 ? $" {state}" : string.Empty;
        return DrawMetricText(g, "BAT", $"{_snapshot.BatteryPercent,2}%{sep}{watts}{eta}", x, y, brush);
    }

    private float DrawMetricText(Graphics g, string label, string value, float x, float y, SolidBrush valueBrush)
    {
        g.DrawString(label, _badgeFont, _labelBrush, x, y + 1f, _typoFormat);
        float labelWidth = g.MeasureString(label, _badgeFont, PointF.Empty, _typoFormat).Width;
        float valueX = x + labelWidth + 6f;
        g.DrawString(value, _mainFont, valueBrush, valueX, y, _typoFormat);
        float valueWidth = g.MeasureString(value, _mainFont, PointF.Empty, _typoFormat).Width;
        return valueX + valueWidth;
    }

    private void DrawMicroBar(Graphics g, float x, float y, float width, int percent, SolidBrush fillBrush)
    {
        if (width < 12f) return;
        const float barHeight = 2.5f;
        g.FillRectangle(_trackBrush, x, y, width, barHeight);
        float fillWidth = Math.Clamp(percent / 100f, 0f, 1f) * width;
        if (fillWidth >= 1f)
        {
            g.FillRectangle(fillBrush, x, y, fillWidth, barHeight);
        }
    }

    private void DrawThermalDot(Graphics g, float x, float y, int? tempCelsius, int usagePercent)
    {
        SolidBrush dotBrush = GetThermalBrush(tempCelsius, usagePercent);
        g.FillEllipse(dotBrush, x, y, 6.5f, 6.5f);
    }

    private void DrawVerticalDivider(Graphics g, float x, float y1, float y2)
    {
        g.DrawLine(_dividerPen, x, y1, x, y2);
    }

    private SolidBrush GetThermalBrush(int? tempCelsius, int usagePercent)
    {
        if (tempCelsius.HasValue)
        {
            if (tempCelsius.Value >= 85) return _coralBrush;
            if (tempCelsius.Value >= 70) return _amberBrush;
            return _normalTextBrush;
        }

        if (usagePercent >= 90) return _coralBrush;
        if (usagePercent >= 75) return _amberBrush;
        return _normalTextBrush;
    }

    private static string FormatSpeed(long kbPerSec)
    {
        if (kbPerSec >= 1024)
        {
            return $"{kbPerSec / 1024.0:0.0}M";
        }
        return $"{kbPerSec}K";
    }

    private static Font CreateMonospaceFont(float size, FontStyle style)
    {
        try
        {
            using var family = new FontFamily("Cascadia Mono");
            return new Font(family, size, style, GraphicsUnit.Point);
        }
        catch
        {
            return new Font("Consolas", size, style, GraphicsUnit.Point);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            SystemEvents.SessionSwitch -= OnSessionSwitch;
            SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;

            _pollTimer.Stop();
            _pollTimer.Dispose();
            _hoverTimer.Stop();
            _hoverTimer.Dispose();
            _hotkeyService.Dispose();

            _mainFont.Dispose();
            _badgeFont.Dispose();
            _smallFont.Dispose();
            _labelBrush.Dispose();
            _normalTextBrush.Dispose();
            _cyanBrush.Dispose();
            _amberBrush.Dispose();
            _coralBrush.Dispose();
            _mutedBrush.Dispose();
            _trackBrush.Dispose();
            _borderPen.Dispose();
            _specularRimPen.Dispose();
            _dividerPen.Dispose();
            _typoFormat.Dispose();
        }
        base.Dispose(disposing);
    }

    #endregion
}
