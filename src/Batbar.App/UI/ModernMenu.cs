using System.Drawing.Drawing2D;
using Microsoft.Win32;

namespace Batbar.App.UI;

/// <summary>
/// Flat, Windows 10/11-like look for menus (dark or light, following the Windows app theme):
/// no 3D borders, no gradient image margin, roomy items, soft rounded hover.
/// </summary>
internal static class ModernMenu
{
    public static ContextMenuStrip Create()
    {
        var dark = IsDarkTheme();
        var menu = new ContextMenuStrip
        {
            Renderer = new Renderer(dark),
            ShowImageMargin = false,
            ShowCheckMargin = true,
            Font = new Font("Segoe UI", 9.5f),
            Padding = new Padding(4, 6, 4, 6),
            BackColor = dark ? Color.FromArgb(43, 43, 43) : Color.FromArgb(249, 249, 249),
            ForeColor = dark ? Color.White : Color.FromArgb(26, 26, 26),
        };
        menu.ItemAdded += (_, e) =>
        {
            if (e.Item is not null) Style(e.Item, menu);
        };
        return menu;
    }

    private static void Style(ToolStripItem item, ContextMenuStrip menu)
    {
        item.Padding = new Padding(6, 5, 12, 5);
        item.ForeColor = menu.ForeColor;
        if (item is ToolStripMenuItem mi)
        {
            mi.DropDown.BackColor = menu.BackColor;
            mi.DropDown.Font = menu.Font;
            mi.DropDown.Padding = menu.Padding;
            if (mi.DropDown is ToolStripDropDownMenu ddm)
            {
                ddm.ShowImageMargin = false;
                ddm.ShowCheckMargin = true;
            }
            mi.DropDown.Renderer = menu.Renderer;
            mi.DropDown.ItemAdded += (_, e) =>
            {
                if (e.Item is not null) Style(e.Item, menu);
            };
        }
    }

    public static bool IsDarkTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int v && v == 0;
        }
        catch
        {
            return false;
        }
    }

    private sealed class Renderer : ToolStripProfessionalRenderer
    {
        private readonly bool _dark;

        public Renderer(bool dark) : base(new Colors(dark))
        {
            _dark = dark;
            RoundedEdges = false;
        }

        private Color Text => _dark ? Color.White : Color.FromArgb(26, 26, 26);
        private Color DisabledText => _dark ? Color.FromArgb(160, 160, 160) : Color.FromArgb(110, 110, 110);
        private Color Hover => _dark ? Color.FromArgb(61, 61, 61) : Color.FromArgb(232, 232, 232);
        private Color Separator => _dark ? Color.FromArgb(70, 70, 70) : Color.FromArgb(220, 220, 220);

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Selected || !e.Item.Enabled) return;
            var r = new Rectangle(2, 0, e.Item.Width - 4, e.Item.Height);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var brush = new SolidBrush(Hover);
            using var path = Rounded(r, 4);
            e.Graphics.FillPath(brush, path);
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled ? Text : DisabledText;
            base.OnRenderItemText(e);
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = Text;
            base.OnRenderArrow(e);
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            // A simple check mark instead of the boxed 3D one.
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = e.ImageRectangle;
            using var pen = new Pen(Text, 1.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            var cx = r.X + r.Width / 2f;
            var cy = r.Y + r.Height / 2f;
            g.DrawLines(pen, new[]
            {
                new PointF(cx - 4.5f, cy + 0.5f),
                new PointF(cx - 1.5f, cy + 3.5f),
                new PointF(cx + 4.5f, cy - 3.5f),
            });
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            var y = e.Item.Height / 2;
            using var pen = new Pen(Separator);
            e.Graphics.DrawLine(pen, 8, y, e.Item.Width - 8, y);
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            using var pen = new Pen(Separator);
            e.Graphics.DrawRectangle(pen, 0, 0, e.AffectedBounds.Width - 1, e.AffectedBounds.Height - 1);
        }

        private static GraphicsPath Rounded(Rectangle r, int radius)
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

    private sealed class Colors : ProfessionalColorTable
    {
        private readonly bool _dark;

        public Colors(bool dark)
        {
            _dark = dark;
            UseSystemColors = false;
        }

        private Color Background => _dark ? Color.FromArgb(43, 43, 43) : Color.FromArgb(249, 249, 249);

        public override Color ToolStripDropDownBackground => Background;
        public override Color ImageMarginGradientBegin => Background;
        public override Color ImageMarginGradientMiddle => Background;
        public override Color ImageMarginGradientEnd => Background;
        public override Color MenuBorder => _dark ? Color.FromArgb(70, 70, 70) : Color.FromArgb(220, 220, 220);
        public override Color MenuItemBorder => Color.Transparent;
        public override Color MenuItemSelected => _dark ? Color.FromArgb(61, 61, 61) : Color.FromArgb(232, 232, 232);
        public override Color SeparatorDark => MenuBorder;
        public override Color SeparatorLight => MenuBorder;
        public override Color CheckBackground => Color.Transparent;
        public override Color CheckSelectedBackground => Color.Transparent;
        public override Color CheckPressedBackground => Color.Transparent;
    }
}
