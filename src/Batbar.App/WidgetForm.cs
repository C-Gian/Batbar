using System.Drawing.Drawing2D;
using System.Drawing.Text;
using Batbar.Core.Models;
using Microsoft.Win32;

namespace Batbar.App;

/// <summary>
/// The widget drawn inside the taskbar: one cell per device.
/// <code>
/// ┌──────────────────┐
/// │        │ [▮▮▮▯]  │
/// │  ICON  │         │
/// │        │   78%   │
/// └──────────────────┘
/// </code>
/// It knows nothing about the taskbar: BatbarContext asks the taskbar module to place it.
/// All sizes below are in "logical" pixels (100% scale) and multiplied by the taskbar scale.
/// </summary>
internal sealed class WidgetForm : Form
{
    private const float CellWidth = 76;      // includes the gap between devices
    private const float CellGap = 12;        // empty space on the right of each cell
    private const float CellPadding = 4;
    private const float IconWidth = 22;
    private const float ColumnWidth = 34;    // battery + percentage column
    private const float BatteryWidth = 18;
    private const float BatteryHeight = 8;

    private readonly ToolTip _toolTip = new() { InitialDelay = 300, ReshowDelay = 100, ShowAlways = true };
    private List<DeviceBattery> _visible = new();
    private int _hoverIndex = -1;
    private Color _keyColor = Color.FromArgb(1, 1, 1);
    private bool _lightTheme;

    public WidgetForm(float scale)
    {
        TaskbarScale = scale;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        Size = new Size(DesiredWidth, (int)(40 * scale));
        ApplyTheme();
        // Turn transparency on before the window exists, so WinForms never needs to rebuild its styles later.
        SetBackgroundSample(null);
    }

    public event EventHandler? RefreshRequested;
    public event EventHandler? ExitRequested;

    /// <summary>Taskbar scale this widget was built for.</summary>
    public float TaskbarScale { get; }

    /// <summary>Width needed to show all visible devices (physical pixels).</summary>
    public int DesiredWidth => (int)Math.Ceiling(Math.Max(1, _visible.Count) * CellWidth * TaskbarScale);

    // Never steal focus from the user's window, never show in Alt+Tab.
    protected override bool ShowWithoutActivation => true;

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

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr GetParent(IntPtr window);

    public void SetDevices(IReadOnlyList<DeviceBattery> devices)
    {
        // Devices that are off are hidden; connected devices with an unreadable battery show "?".
        var visible = devices.Where(d => d.Connected).ToList();

        // Repaint only when something visible changed (name, kind, percentage, charging).
        static string Key(DeviceBattery d) => $"{d.Id}|{d.Name}|{d.Kind}|{d.Percent}|{d.Charging}";
        if (visible.Select(Key).SequenceEqual(_visible.Select(Key))) return;

        _visible = visible;
        _hoverIndex = -1;
        Invalidate();
    }

    /// <summary>
    /// Pixels painted with this color become transparent, so the taskbar shows through.
    /// Using (almost) the taskbar's own color keeps anti-aliased edges looking right.
    /// </summary>
    public void SetBackgroundSample(Color? taskbarColor)
    {
        var c = taskbarColor ?? (_lightTheme ? Color.FromArgb(238, 238, 238) : Color.FromArgb(16, 16, 16));
        // Avoid colliding with the colors we draw with (pure white/black text).
        if (c.ToArgb() == Color.White.ToArgb() || c.ToArgb() == Color.Black.ToArgb())
            c = Color.FromArgb(c.R ^ 1, c.G, c.B);
        _keyColor = c;
        BackColor = c;
        TransparencyKey = c;
        Invalidate();
    }

    public void ApplyTheme()
    {
        _lightTheme = IsTaskbarLight();
        Invalidate();
    }

    // ---------------------------------------------------------------
    // Painting
    // ---------------------------------------------------------------
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(_keyColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit; // grayscale: ClearType breaks on transparency

        var cell = CellWidth * TaskbarScale;
        if (_visible.Count == 0)
        {
            DrawCell(g, new RectangleF(0, 0, cell, ClientSize.Height), null);
            return;
        }

        for (var i = 0; i < _visible.Count; i++)
            DrawCell(g, new RectangleF(i * cell, 0, cell, ClientSize.Height), _visible[i]);
    }

    private void DrawCell(Graphics g, RectangleF cell, DeviceBattery? device)
    {
        var s = TaskbarScale;
        var fg = _lightTheme ? Color.FromArgb(24, 24, 24) : Color.White;
        var midY = cell.Height / 2;

        // Left: device icon (Segoe MDL2 Assets glyphs, built into Windows 10/11).
        using (var iconFont = new Font("Segoe MDL2 Assets", 18 * s, GraphicsUnit.Pixel))
        using (var iconBrush = new SolidBrush(fg))
        using (var center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
        {
            var iconRect = new RectangleF(cell.X + CellPadding * s, 0, IconWidth * s, cell.Height);
            g.DrawString(Glyph(device?.Kind ?? DeviceKind.Unknown), iconFont, iconBrush, iconRect, center);
        }

        var column = new RectangleF(cell.X + (CellPadding + IconWidth + CellPadding) * s, 0, ColumnWidth * s, cell.Height);
        var level = LevelColor(device?.Percent);

        // Right, top: small battery, centered in the column.
        var body = new RectangleF(column.X + (column.Width - BatteryWidth * s) / 2 - 1 * s, midY - 12 * s,
                                  BatteryWidth * s, BatteryHeight * s);
        using (var pen = new Pen(fg, Math.Max(1, s)))
        using (var fgBrush = new SolidBrush(fg))
        {
            g.DrawRectangle(pen, body.X, body.Y, body.Width, body.Height);
            g.FillRectangle(fgBrush, body.Right + 0.5f * s, body.Y + 2 * s, 1.5f * s, body.Height - 4 * s);
        }

        if (device?.Percent is int percent)
        {
            var inner = RectangleF.Inflate(body, -1.5f * s, -1.5f * s);
            inner.Width = Math.Max(1, inner.Width * Math.Clamp(percent, 0, 100) / 100f);
            using var fill = new SolidBrush(level ?? fg);
            g.FillRectangle(fill, inner);
        }

        // Right, bottom: bigger percentage.
        var text = device is null ? "–" : device.Percent is int p ? $"{p}%" : "?";
        using (var font = new Font("Segoe UI", 14 * s, FontStyle.Bold, GraphicsUnit.Pixel))
        using (var brush = new SolidBrush(level ?? fg))
        using (var center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Near })
        {
            var textRect = new RectangleF(column.X - 4 * s, midY - 3 * s, column.Width + 8 * s, 18 * s);
            g.DrawString(text, font, brush, textRect, center);
        }
    }

    /// <summary>
    /// Continuous color from the charge: hue goes smoothly from red (0%) through orange/yellow to green (100%).
    /// No thresholds: every percentage has its own color.
    /// </summary>
    private Color? LevelColor(int? percent)
    {
        if (percent is not int p) return null;
        var hue = 120.0 * Math.Clamp(p, 0, 100) / 100.0;   // 0 = red, 60 = yellow, 120 = green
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
    // Mouse: tooltip on hover, menu on click
    // ---------------------------------------------------------------
    private int IndexAt(int x) => (int)(x / (CellWidth * TaskbarScale));

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var index = IndexAt(e.X);
        if (index == _hoverIndex) return;
        _hoverIndex = index;
        _toolTip.SetToolTip(this, TooltipFor(index));
    }

    private string TooltipFor(int index)
    {
        if (index < 0 || index >= _visible.Count) return UiText.NoDevices;
        var d = _visible[index];
        var battery = d.Percent is int p ? $"{p}%" : UiText.BatteryUnknown;
        var charging = d.Charging switch
        {
            ChargingState.Charging => $" ({UiText.Charging})",
            ChargingState.Full => $" ({UiText.Full})",
            _ => "",
        };
        return $"{d.Name}\n{battery}{charging}";
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button is not (MouseButtons.Left or MouseButtons.Right)) return;

        var index = IndexAt(e.X);
        var menu = new ContextMenuStrip();
        if (index >= 0 && index < _visible.Count)
        {
            menu.Items.Add(new ToolStripMenuItem(_visible[index].Name) { Enabled = false });
            menu.Items.Add(new ToolStripSeparator());
        }
        menu.Items.Add(UiText.RefreshNow, null, (_, _) => RefreshRequested?.Invoke(this, EventArgs.Empty));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(UiText.Exit, null, (_, _) => ExitRequested?.Invoke(this, EventArgs.Empty));
        menu.Closed += (_, _) =>
        {
            if (IsHandleCreated && !IsDisposed) BeginInvoke(new Action(menu.Dispose));
            else menu.Dispose();
        };
        menu.Show(Cursor.Position);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _toolTip.Dispose();
        base.Dispose(disposing);
    }
}
