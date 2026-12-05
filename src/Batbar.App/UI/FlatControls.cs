using System.Drawing.Drawing2D;

namespace Batbar.App.UI;

/// <summary>
/// Drop-down list fully drawn with the palette. The system combo box keeps light parts
/// (arrow button, border) in dark mode, so we paint the whole closed control ourselves.
/// </summary>
internal sealed class FlatComboBox : ComboBox
{
    private const int WM_PAINT = 0x000F;
    private Palette _palette = Palette.Current;
    private bool _hover;

    public FlatComboBox()
    {
        DropDownStyle = ComboBoxStyle.DropDownList;
        DrawMode = DrawMode.OwnerDrawFixed;
        FlatStyle = FlatStyle.Flat;
        Cursor = Cursors.Hand;
        ApplyPalette();
    }

    public Palette Palette
    {
        get => _palette;
        set
        {
            _palette = value;
            ApplyPalette();
            Invalidate();
        }
    }

    private void ApplyPalette()
    {
        BackColor = _palette.Surface;
        ForeColor = _palette.Text;
    }

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        ItemHeight = (int)(Font.Height * 1.6);
    }

    // Items of the open list.
    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        if (e.Index < 0) return;
        var selected = (e.State & DrawItemState.Selected) != 0;
        using (var back = new SolidBrush(selected ? _palette.SurfaceHover : _palette.Surface))
            e.Graphics.FillRectangle(back, e.Bounds);
        var bounds = new Rectangle(e.Bounds.X + 8, e.Bounds.Y, e.Bounds.Width - 8, e.Bounds.Height);
        TextRenderer.DrawText(e.Graphics, GetItemText(Items[e.Index]), Font, bounds, _palette.Text,
            TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        _hover = true;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _hover = false;
        Invalidate();
    }

    protected override void OnDropDownClosed(EventArgs e)
    {
        base.OnDropDownClosed(e);
        Invalidate();
    }

    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        if (m.Msg == WM_PAINT) PaintClosedControl();
    }

    private void PaintClosedControl()
    {
        using var g = Graphics.FromHwnd(Handle);
        var r = new Rectangle(0, 0, Width, Height);
        var enabled = Enabled;

        using (var back = new SolidBrush(enabled && (_hover || DroppedDown) ? _palette.SurfaceHover : _palette.Surface))
            g.FillRectangle(back, r);

        var textColor = enabled ? _palette.Text : _palette.MutedText;
        var textRect = new Rectangle(8, 0, Width - 32, Height);
        TextRenderer.DrawText(g, SelectedIndex >= 0 ? GetItemText(SelectedItem) : "", Font, textRect, textColor,
            TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);

        // Chevron.
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var cx = Width - 16f;
        var cy = Height / 2f;
        using (var pen = new Pen(enabled ? _palette.MutedText : _palette.Border, 1.5f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            g.DrawLines(pen, new[] { new PointF(cx - 4, cy - 2), new PointF(cx, cy + 2), new PointF(cx + 4, cy - 2) });

        // Border (accent when open or focused).
        g.SmoothingMode = SmoothingMode.None;
        using var border = new Pen(Focused || DroppedDown ? _palette.Accent : _palette.Border);
        g.DrawRectangle(border, 0, 0, Width - 1, Height - 1);
    }
}

/// <summary>Check box drawn with the palette: rounded box, accent fill and white check mark when checked.</summary>
internal sealed class FlatCheckBox : CheckBox
{
    private const int BoxSize = 18;
    private const int Gap = 10;
    private Palette _palette = Palette.Current;
    private bool _hover;

    public FlatCheckBox()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        Cursor = Cursors.Hand;
        AutoSize = true;
    }

    public Palette Palette
    {
        get => _palette;
        set
        {
            _palette = value;
            Invalidate();
        }
    }

    public override Size GetPreferredSize(Size proposedSize)
    {
        var text = TextRenderer.MeasureText(Text, Font);
        return new Size(BoxSize + Gap + text.Width + 2, Math.Max(BoxSize + 4, text.Height + 4));
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        _hover = true;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _hover = false;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? _palette.Window);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        var box = new RectangleF(0.5f, (Height - BoxSize) / 2f, BoxSize - 1, BoxSize - 1);
        using var path = Rounded(box, 4);

        if (Checked)
        {
            using var fill = new SolidBrush(_hover ? _palette.AccentHover : _palette.Accent);
            g.FillPath(fill, path);
            using var pen = new Pen(_palette.AccentText, 1.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            var cx = box.X + box.Width / 2;
            var cy = box.Y + box.Height / 2;
            g.DrawLines(pen, new[] { new PointF(cx - 4, cy), new PointF(cx - 1, cy + 3), new PointF(cx + 4.5f, cy - 3.5f) });
        }
        else
        {
            using var fill = new SolidBrush(_hover ? _palette.SurfaceHover : _palette.Surface);
            g.FillPath(fill, path);
            using var pen = new Pen(_palette.MutedText, 1f);
            g.DrawPath(pen, path);
        }

        var textRect = new Rectangle(BoxSize + Gap, 0, Width - BoxSize - Gap, Height);
        TextRenderer.DrawText(g, Text, Font, textRect, Enabled ? _palette.Text : _palette.MutedText,
            TextFormatFlags.VerticalCenter | TextFormatFlags.Left);

        if (Focused && ShowFocusCues)
            ControlPaint.DrawFocusRectangle(g, new Rectangle(BoxSize + Gap - 2, 1, Width - BoxSize - Gap + 1, Height - 2));
    }

    private static GraphicsPath Rounded(RectangleF r, float radius)
    {
        var d = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}
