using System.Drawing.Drawing2D;
using System.Drawing.Text;
using Batbar.Core.Diagnostics;
using Batbar.Core.Models;
using Microsoft.Win32;

namespace Batbar.App;

/// <summary>
/// The widget drawn inside the taskbar: one cell per device.
/// It knows nothing about the taskbar: BatbarContext asks the taskbar module to place it.
/// Rendering: a 32-bit image with real transparency (see <see cref="LayeredWindow"/>);
/// if Windows refuses it, falls back to a "color key" (one color made transparent).
/// All sizes are logical pixels (100% scale), multiplied by the taskbar scale.
/// </summary>
internal sealed class WidgetForm : Form
{
    private const float TextSize = 15;

    private int Px(float logical) => (int)MathF.Round(logical * TaskbarScale, MidpointRounding.AwayFromZero);
    private int PaddingX => Px(3);
    private int LabelGap => Px(2);
    private int LabelWidth => Px(38);
    private int CellSpacing => Px(3);
    private int CellWidth => 2 * PaddingX + _ring.Diameter + (_minimal ? 0 : LabelGap + LabelWidth);

    private readonly ToolTip _toolTip = new() { InitialDelay = 400, ReshowDelay = 100, ShowAlways = true };
    private readonly DeviceRing _ring;
    private List<DeviceBattery> _visible = new();
    private int _hoverIndex = -1;
    private bool _minimal;
    private bool _lightTheme;
    private bool _useColorKey;
    private Color _keyColor = Color.FromArgb(16, 16, 16);

    public WidgetForm(float scale)
    {
        TaskbarScale = scale;
        _ring = new DeviceRing(scale);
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
            return n * CellWidth + (n - 1) * CellSpacing;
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
    public void SetDevices(IReadOnlyList<DeviceBattery> devices, bool minimal)
    {
        // The list is already filtered by the user's settings (hidden devices, devices that are off).
        var visible = devices.ToList();

        // Redraw only when the layout or visible device data changes.
        static string Key(DeviceBattery d) => $"{d.Id}|{d.Name}|{d.Kind}|{d.Percent}|{d.Charging}|{d.Connected}";
        if (_minimal == minimal && visible.Select(Key).SequenceEqual(_visible.Select(Key))) return;

        _visible = visible;
        _minimal = minimal;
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
            DrawContent(g);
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
        DrawContent(e.Graphics);
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        if (_useColorKey) base.OnPaintBackground(e);
    }

    // ---------------------------------------------------------------
    // Drawing
    // ---------------------------------------------------------------
    private void DrawContent(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

        if (_visible.Count == 0)
            return;

        using var font = _minimal ? null : new Font("Trebuchet MS", Px(TextSize), FontStyle.Bold, GraphicsUnit.Pixel);
        using var format = StringFormat.GenericTypographic;
        // Anchor every label to its ring and reserve enough width for 100%.
        format.FormatFlags |= StringFormatFlags.NoWrap;
        format.LineAlignment = StringAlignment.Center;
        for (var i = 0; i < _visible.Count; i++)
        {
            var device = _visible[i];
            var cell = new Rectangle(i * (CellWidth + CellSpacing), 0, CellWidth, ClientSize.Height);

            if (i == _hoverIndex && !_useColorKey && cell.Height > Px(6))
            {
                var hover = RectangleF.Inflate(cell, 0, -Px(3));
                using var brush = new SolidBrush(_lightTheme ? Color.FromArgb(28, 0, 0, 0) : Color.FromArgb(26, 255, 255, 255));
                using var path = DeviceRing.RoundedRect(hover, Px(4));
                g.FillPath(brush, path);
            }

            var ring = new Point(cell.X + PaddingX, (cell.Height - _ring.Diameter) / 2);
            _ring.Draw(g, ring, device, _lightTheme);

            if (font is null) continue;

            var label = !device.Connected ? "\u2013" : device.Percent is int p ? $"{p}%" : "?";
            var labelRect = new RectangleF(ring.X + _ring.Diameter + LabelGap, 0, LabelWidth, cell.Height);
            using var text = new SolidBrush(DeviceRing.Foreground(_lightTheme, !device.Connected));
            g.DrawString(label, font, text, labelRect, format);
        }
    }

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
        if (x < 0) return -1;
        var i = x / (CellWidth + CellSpacing);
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
        if (disposing)
        {
            _toolTip.Dispose();
            _ring.Dispose();
        }
        base.Dispose(disposing);
    }
}
