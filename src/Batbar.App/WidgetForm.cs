using System.Drawing.Drawing2D;
using System.Drawing.Text;
using Batbar.Core.Diagnostics;
using Batbar.Core.Models;
using Microsoft.Win32;

namespace Batbar.App;

/// <summary>
/// The widget drawn inside the taskbar: one cell per device.
/// <code>
///  ┌───────────────────────┐
///  │        ▭▭▭▭▭▯          │
///  │  ICON                 │
///  │         78%           │
///  └───────────────────────┘
/// </code>
/// It knows nothing about the taskbar: BatbarContext asks the taskbar module to place it.
/// Rendering: a 32-bit image with real transparency (see <see cref="LayeredWindow"/>);
/// if Windows refuses it, falls back to a "color key" (one color made transparent).
/// All sizes are logical pixels (100% scale), multiplied by the taskbar scale.
/// </summary>
internal sealed class WidgetForm : Form
{
    // Layout (logical px). Cell = [pad][icon][gap][battery + %][pad], cells separated by CellSpacing.
    private const float PadX = 7;
    private const float IconBox = 17;
    private const float IconGlyph = 16;
    private const float IconToColumn = 3;    // icon and battery/% read as one unit
    private const float ColumnWidth = 29;    // fits "100%"
    private const float CellSpacing = 6;     // clear separation between devices
    private const float BatteryWidth = 17;
    private const float BatteryHeight = 8;
    private const float BatteryToText = 0.5f;
    private const float TextSize = 12.5f;
    private const float HoverInsetY = 3;
    private const float CellWidth = PadX + IconBox + IconToColumn + ColumnWidth + PadX;

    private readonly ToolTip _toolTip = new() { InitialDelay = 400, ReshowDelay = 100, ShowAlways = true };
    private List<DeviceBattery> _visible = new();
    private int _hoverIndex = -1;
    private bool _lightTheme;
    private bool _useColorKey;
    private Color _keyColor = Color.FromArgb(16, 16, 16);

    public WidgetForm(float scale)
    {
        TaskbarScale = scale;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
        Size = new Size(DesiredWidth, (int)(40 * scale));
        _lightTheme = IsTaskbarLight();
    }

    public event EventHandler<DeviceBattery?>? MenuRequested;

    /// <summary>Taskbar scale this widget was built for.</summary>
    public float TaskbarScale { get; }

    /// <summary>Width needed to show all visible devices (physical pixels).</summary>
    public int DesiredWidth
    {
        get
        {
            // No devices yet: take (almost) no space and draw nothing. One pixel keeps the layered
            // window valid; the notification-area icon still gives access to the menu.
            var n = _visible.Count;
            if (n == 0) return 1;
            return (int)Math.Ceiling((n * CellWidth + (n - 1) * CellSpacing) * TaskbarScale);
        }
    }

    // Never steal focus from the user's window, never show in Alt+Tab.
    protected override bool ShowWithoutActivation => true;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr GetParent(IntPtr window);

    protected override CreateParams CreateParams
    {
        get
        {
            const int WS_EX_TOOLWINDOW = 0x00000080;
            const int WS_EX_NOACTIVATE = 0x08000000;
            const int WS_CHILD = 0x40000000;
            const int WS_POPUP = unchecked((int)0x80000000);
            var cp = base.CreateParams;
            cp.ExStyle |= WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
            if (!_useColorKey) cp.ExStyle |= LayeredWindow.WS_EX_LAYERED;

            // Once the taskbar module has made us a child of the taskbar, keep it that way
            // if WinForms ever re-applies our styles.
            if (IsHandleCreated && GetParent(Handle) != IntPtr.Zero)
            {
                cp.Style = (cp.Style & ~WS_POPUP) | WS_CHILD;
                cp.Parent = GetParent(Handle);
            }
            return cp;
        }
    }

    // ---------------------------------------------------------------
    // Public API used by BatbarContext
    // ---------------------------------------------------------------
    public void SetDevices(IReadOnlyList<DeviceBattery> devices)
    {
        // The list is already filtered by the user's settings (hidden devices, devices that are off).
        var visible = devices.ToList();

        // Redraw only when something visible changed (name, kind, percentage, charging).
        static string Key(DeviceBattery d) => $"{d.Id}|{d.Name}|{d.Kind}|{d.Percent}|{d.Charging}|{d.Connected}";
        if (visible.Select(Key).SequenceEqual(_visible.Select(Key))) return;

        _visible = visible;
        _hoverIndex = -1;
        Redraw();
    }

    /// <summary>Color under the widget, used only by the color-key fallback.</summary>
    public void SetBackgroundSample(Color? taskbarColor)
    {
        var c = taskbarColor ?? (_lightTheme ? Color.FromArgb(238, 238, 238) : Color.FromArgb(16, 16, 16));
        if (c.ToArgb() == Color.White.ToArgb() || c.ToArgb() == Color.Black.ToArgb())
            c = Color.FromArgb(c.R ^ 1, c.G, c.B);
        _keyColor = c;
        if (_useColorKey)
        {
            BackColor = c;
            TransparencyKey = c;
        }
        Redraw();
    }

    public void ApplyTheme()
    {
        _lightTheme = IsTaskbarLight();
        Redraw();
    }

    /// <summary>Draws the widget now (call after any change).</summary>
    public void Redraw()
    {
        if (!IsHandleCreated || IsDisposed || ClientSize.Width <= 0 || ClientSize.Height <= 0) return;

        if (_useColorKey)
        {
            Invalidate();
            return;
        }

        using var canvas = LayeredWindow.CreateCanvas(ClientSize.Width, ClientSize.Height);
        using (var g = Graphics.FromImage(canvas))
        {
            // Alpha 1 (invisible) instead of 0: fully transparent pixels would let clicks fall through.
            g.Clear(Color.FromArgb(1, 0, 0, 0));
            DrawContent(g, TextRenderingHint.AntiAlias);
        }

        if (LayeredWindow.Update(Handle, canvas, out var error)) return;

        // Windows refused per-pixel transparency here: switch to the color-key fallback.
        Log.Warn($"Widget: UpdateLayeredWindow failed (error {error}), using color-key rendering");
        _useColorKey = true;
        BackColor = _keyColor;
        TransparencyKey = _keyColor;
        UpdateStyles();
        Invalidate();
    }

    // ---------------------------------------------------------------
    // Window events
    // ---------------------------------------------------------------
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Redraw();
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (Visible) Redraw();
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        Redraw();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (!_useColorKey) return; // layered mode: content is pushed by Redraw()
        e.Graphics.Clear(_keyColor);
        DrawContent(e.Graphics, TextRenderingHint.AntiAliasGridFit);
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        if (_useColorKey) base.OnPaintBackground(e);
    }

    // ---------------------------------------------------------------
    // Drawing
    // ---------------------------------------------------------------
    private void DrawContent(Graphics g, TextRenderingHint textHint)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.TextRenderingHint = textHint;

        if (_visible.Count == 0)
            return;

        for (var i = 0; i < _visible.Count; i++)
            DrawCell(g, i, _visible[i]);
    }

    private RectangleF CellRect(int index)
    {
        var s = TaskbarScale;
        return new RectangleF(index * (CellWidth + CellSpacing) * s, 0, CellWidth * s, ClientSize.Height);
    }

    private void DrawCell(Graphics g, int index, DeviceBattery? device)
    {
        var s = TaskbarScale;
        var cell = CellRect(index);
        var fg = _lightTheme ? Color.FromArgb(230, 20, 20, 20) : Color.FromArgb(240, 255, 255, 255);
        var muted = _lightTheme ? Color.FromArgb(140, 20, 20, 20) : Color.FromArgb(150, 255, 255, 255);
        var off = device is not null && !device.Connected;
        var level = off ? null : LevelColor(device?.Percent);
        if (off) fg = muted; // devices that are off are drawn dimmed

        // Hover: soft rounded highlight, like the taskbar's own buttons.
        if (index == _hoverIndex && !_useColorKey)
        {
            var hover = RectangleF.Inflate(cell, 0, -HoverInsetY * s);
            using var hoverBrush = new SolidBrush(_lightTheme ? Color.FromArgb(28, 0, 0, 0) : Color.FromArgb(26, 255, 255, 255));
            using var path = RoundedRect(hover, 4 * s);
            g.FillPath(hoverBrush, path);
        }

        // Left: device icon (Segoe MDL2 Assets, built into Windows 10/11), vertically centered.
        var iconRect = new RectangleF(cell.X + PadX * s, 0, IconBox * s, cell.Height);
        using (var iconFont = new Font("Segoe MDL2 Assets", IconGlyph * s, GraphicsUnit.Pixel))
        using (var iconBrush = new SolidBrush(device is null ? muted : fg))
        using (var center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
        {
            g.DrawString(Glyph(device?.Kind ?? DeviceKind.Unknown), iconFont, iconBrush, iconRect, center);
        }

        // Right column: battery on top, percentage below, the pair centered vertically.
        using var textFont = new Font("Segoe UI Semibold", TextSize * s, GraphicsUnit.Pixel);
        var text = device is null || off ? "–" : device.Percent is int p ? $"{p}%" : "?";
        var textSize = g.MeasureString(text, textFont, PointF.Empty, StringFormat.GenericTypographic);
        var blockHeight = BatteryHeight * s + BatteryToText * s + textSize.Height;
        var column = new RectangleF(iconRect.Right + IconToColumn * s, 0, ColumnWidth * s, cell.Height);
        var top = (cell.Height - blockHeight) / 2;

        // Battery: rounded outline + small terminal + rounded fill.
        var body = new RectangleF(column.X + 1 * s, top, BatteryWidth * s, BatteryHeight * s);
        using (var pen = new Pen(device is null ? muted : fg, Math.Max(1f, 1.1f * s)))
        using (var outline = RoundedRect(body, 2 * s))
        using (var nub = new SolidBrush(device is null ? muted : fg))
        {
            g.DrawPath(pen, outline);
            g.FillRectangle(nub, body.Right + 1 * s, body.Y + body.Height * 0.3f, 1.6f * s, body.Height * 0.4f);
        }

        if (!off && device?.Percent is int percent && percent > 0)
        {
            var inner = RectangleF.Inflate(body, -2 * s, -2 * s);
            inner.Width = Math.Max(1.5f * s, inner.Width * Math.Clamp(percent, 0, 100) / 100f);
            using var fill = new SolidBrush(level ?? fg);
            using var fillPath = RoundedRect(inner, 0.8f * s);
            g.FillPath(fill, fillPath);
        }

        // Percentage, left-aligned under the battery (both hug the icon).
        using (var brush = new SolidBrush(device is null ? muted : level ?? fg))
        {
            var x = column.X;
            var y = body.Bottom + BatteryToText * s;
            g.DrawString(text, textFont, brush, x, y, StringFormat.GenericTypographic);
        }
    }

    private static GraphicsPath RoundedRect(RectangleF r, float radius)
    {
        var d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        var path = new GraphicsPath();
        if (d <= 0.5f)
        {
            path.AddRectangle(r);
            return path;
        }
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    /// <summary>
    /// Continuous color from the charge: hue goes smoothly from red (0%) through orange/yellow to green (100%).
    /// No thresholds: every percentage has its own color.
    /// </summary>
    private Color? LevelColor(int? percent)
    {
        if (percent is not int p) return null;
        var hue = 120.0 * Math.Clamp(p, 0, 100) / 100.0; // 0 = red, 60 = yellow, 120 = green
        return _lightTheme ? FromHsv(hue, 0.85, 0.70) : FromHsv(hue, 0.70, 0.95);
    }

    private static Color FromHsv(double hue, double saturation, double value)
    {
        var c = value * saturation;
        var x = c * (1 - Math.Abs(hue / 60 % 2 - 1));
        var m = value - c;
        var (r, g, b) = hue switch
        {
            < 60 => (c, x, 0.0),
            < 120 => (x, c, 0.0),
            _ => (0.0, c, x),
        };
        return Color.FromArgb((int)Math.Round((r + m) * 255), (int)Math.Round((g + m) * 255), (int)Math.Round((b + m) * 255));
    }

    private static string Glyph(DeviceKind kind) => kind switch
    {
        DeviceKind.Mouse => "",
        DeviceKind.Keyboard => "",
        DeviceKind.Headset => "",
        DeviceKind.Controller => "",
        _ => "",
    };

    private static bool IsTaskbarLight()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("SystemUsesLightTheme") is int v && v == 1;
        }
        catch
        {
            return false;
        }
    }

    // ---------------------------------------------------------------
    // Mouse: hover highlight + tooltip, menu on click
    // ---------------------------------------------------------------
    private int IndexAt(int x)
    {
        var i = (int)(x / ((CellWidth + CellSpacing) * TaskbarScale));
        return i >= 0 && i < Math.Max(1, _visible.Count) ? i : -1;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var index = IndexAt(e.X);
        if (index == _hoverIndex) return;
        _hoverIndex = index;
        _toolTip.SetToolTip(this, TooltipFor(index));
        Redraw();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hoverIndex == -1) return;
        _hoverIndex = -1;
        Redraw();
    }

    private string TooltipFor(int index)
    {
        if (index < 0 || index >= _visible.Count) return Loc.T("NoDevices");
        var d = _visible[index];
        if (!d.Connected) return $"{d.Name}\n{Loc.T("Off")}";
        var battery = d.Percent is int p ? $"{p}%" : Loc.T("BatteryUnknown");
        var charging = d.Charging switch
        {
            ChargingState.Charging => $" · {Loc.T("Charging")}",
            ChargingState.Full => $" · {Loc.T("Full")}",
            _ => "",
        };
        return $"{d.Name}\n{battery}{charging}";
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button is not (MouseButtons.Left or MouseButtons.Right)) return;
        var index = IndexAt(e.X);
        MenuRequested?.Invoke(this, index >= 0 && index < _visible.Count ? _visible[index] : null);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _toolTip.Dispose();
        base.Dispose(disposing);
    }
}
