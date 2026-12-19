using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using Batbar.Core.Models;

namespace Batbar.App;

/// <summary>Device marks rendered at the widget's physical DPI and reused across paints.</summary>
internal sealed class DeviceRing(float scale) : IDisposable
{
    private const int CacheLimit = 128;
    private readonly Dictionary<Appearance, Bitmap> _cache = new();

    private readonly record struct Appearance(DeviceKind Kind, int? Percent, bool Connected, bool Charging, bool Light);

    public int Diameter { get; } = (int)MathF.Round(26 * scale);

    public void Draw(Graphics g, Point location, DeviceBattery device, bool light)
    {
        var connected = device.Connected;
        var percent = connected && device.Percent is int p ? Math.Clamp(p, 0, 100) : (int?)null;
        var key = new Appearance(device.Kind, percent, connected, connected && device.Charging == ChargingState.Charging, light);
        if (!_cache.TryGetValue(key, out var bitmap))
        {
            if (_cache.Count >= CacheLimit)
            {
                var previous = _cache.First();
                previous.Value.Dispose();
                _cache.Remove(previous.Key);
            }
            bitmap = Render(key);
            _cache.Add(key, bitmap);
        }

        g.DrawImageUnscaled(bitmap, location);
    }

    public static Color Foreground(bool light, bool muted) => (light, muted) switch
    {
        (true, true) => Color.FromArgb(132, 25, 30, 35),
        (true, false) => Color.FromArgb(25, 30, 35),
        (false, true) => Color.FromArgb(150, 247, 249, 252),
        _ => Color.FromArgb(247, 249, 252),
    };

    private Bitmap Render(Appearance device)
    {
        var bitmap = new Bitmap(Diameter, Diameter, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(bitmap);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.Half;

        var fg = Foreground(device.Light, !device.Connected);
        var stroke = MathF.Round(2 * scale, MidpointRounding.AwayFromZero);
        var inset = stroke / 2 + 1;
        var arc = new RectangleF(inset, inset, Diameter - 2 * inset, Diameter - 2 * inset);
        var track = Color.FromArgb(device.Percent.HasValue ? 53 : 100, Foreground(device.Light, false));
        using var pen = new Pen(track, stroke) { StartCap = LineCap.Round, EndCap = LineCap.Round };

        if (device.Percent is int percent)
        {
            g.DrawEllipse(pen, arc);
            pen.Color = LevelColor(percent, device.Light);
            if (percent == 100)
                g.DrawEllipse(pen, arc);
            else if (percent > 0)
                g.DrawArc(pen, arc, -90, 3.6f * percent);
            else
            {
                using var dot = new SolidBrush(pen.Color);
                g.FillEllipse(dot, (Diameter - stroke) / 2f, arc.Top - stroke / 2, stroke, stroke);
            }
        }
        else
        {
            for (var angle = -90; angle < 270; angle += 60)
                g.DrawArc(pen, arc, angle + 8, 39);
        }

        var glyphSize = MathF.Round(14 * scale);
        var glyphInset = (Diameter - glyphSize) / 2f;
        g.TranslateTransform(glyphInset, glyphInset);
        g.ScaleTransform(glyphSize / 14, glyphSize / 14);
        DrawGlyph(g, device.Kind, fg, MathF.Round(1.65f * scale) * 14 / glyphSize);
        g.ResetTransform();

        if (device.Charging) DrawChargingBolt(g, device.Light);
        return bitmap;
    }

    private static Color LevelColor(int percent, bool light) => (percent, light) switch
    {
        (<= 10, true) => Color.FromArgb(196, 43, 62),
        (<= 10, false) => Color.FromArgb(255, 104, 119),
        (<= 20, true) => Color.FromArgb(150, 94, 0),
        (<= 20, false) => Color.FromArgb(255, 190, 84),
        (_, true) => Color.FromArgb(0, 125, 68),
        _ => Color.FromArgb(46, 204, 113),
    };

    private void DrawChargingBolt(Graphics g, bool light)
    {
        // A transparent cutout keeps the badge legible over both the ring and the taskbar.
        var extent = Diameter / scale;
        g.ScaleTransform(scale, scale);
        g.TranslateTransform(extent - 5, extent - 5);
        var bolt = new PointF[]
        {
            new(-3, 0.6f), new(1, -4.1f), new(0.7f, -1), new(3.1f, -1), new(-0.9f, 4), new(-0.6f, 0.6f),
        };
        using var outline = new Pen(Color.Transparent, 2.2f) { LineJoin = LineJoin.Round };
        g.CompositingMode = CompositingMode.SourceCopy;
        g.DrawPolygon(outline, bolt);
        g.CompositingMode = CompositingMode.SourceOver;
        using var fill = new SolidBrush(light ? Color.FromArgb(0, 94, 173) : Color.FromArgb(132, 202, 255));
        g.FillPolygon(fill, bolt);
    }

    private static void DrawGlyph(Graphics g, DeviceKind kind, Color color, float stroke)
    {
        using var pen = new Pen(color, stroke)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
            LineJoin = LineJoin.Round,
        };
        using var fill = new SolidBrush(color);

        switch (kind)
        {
            case DeviceKind.Mouse:
                DrawRoundedOutline(g, pen, new RectangleF(3, 0.8f, 8, 12.4f), 4);
                g.DrawLine(pen, 7, 3.3f, 7, 5);
                break;
            case DeviceKind.Keyboard:
                DrawRoundedOutline(g, pen, new RectangleF(0.7f, 3.5f, 12.6f, 7), 1.4f);
                g.FillRectangle(fill, 3.1f, 5.3f, 1.4f, 1.4f);
                g.FillRectangle(fill, 6.3f, 5.3f, 1.4f, 1.4f);
                g.FillRectangle(fill, 9.5f, 5.3f, 1.4f, 1.4f);
                g.DrawLine(pen, 4.8f, 8.4f, 9.2f, 8.4f);
                break;
            case DeviceKind.Headset:
                g.DrawArc(pen, 1.7f, 1.5f, 10.6f, 10.6f, 180, 180);
                DrawRoundedOutline(g, pen, new RectangleF(1.7f, 6.7f, 2.1f, 5.3f), 1.05f);
                DrawRoundedOutline(g, pen, new RectangleF(10.2f, 6.7f, 2.1f, 5.3f), 1.05f);
                break;
            case DeviceKind.Controller:
                using (var body = new GraphicsPath())
                {
                    body.AddLine(4.5f, 3.4f, 9.5f, 3.4f);
                    body.AddBezier(9.5f, 3.4f, 12.2f, 3.4f, 12.5f, 6.1f, 13.2f, 9.3f);
                    body.AddBezier(13.2f, 9.3f, 13.6f, 11.3f, 12.1f, 12.3f, 10.6f, 11.1f);
                    body.AddLines(new PointF[] { new(10.6f, 11.1f), new(9.1f, 9.6f), new(4.9f, 9.6f), new(3.4f, 11.1f) });
                    body.AddBezier(3.4f, 11.1f, 1.9f, 12.3f, 0.4f, 11.3f, 0.8f, 9.3f);
                    body.AddBezier(0.8f, 9.3f, 1.5f, 6.1f, 1.8f, 3.4f, 4.5f, 3.4f);
                    body.CloseFigure();
                    g.DrawPath(pen, body);
                }
                g.DrawLine(pen, 3.6f, 6.7f, 5.6f, 6.7f);
                g.DrawLine(pen, 4.6f, 5.7f, 4.6f, 7.7f);
                g.FillEllipse(fill, 8.6f, 5.8f, 1.8f, 1.8f);
                break;
            default:
                DrawRoundedOutline(g, pen, new RectangleF(1.6f, 2.7f, 10.8f, 7.2f), 1.5f);
                g.DrawLine(pen, 5.2f, 12.2f, 8.8f, 12.2f);
                break;
        }
    }

    private static void DrawRoundedOutline(Graphics g, Pen pen, RectangleF rect, float radius)
    {
        using var path = RoundedRect(rect, radius);
        g.DrawPath(pen, path);
    }

    internal static GraphicsPath RoundedRect(RectangleF r, float radius)
    {
        var d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        var path = new GraphicsPath();
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    public void Dispose()
    {
        foreach (var bitmap in _cache.Values)
            bitmap.Dispose();
        _cache.Clear();
    }
}
