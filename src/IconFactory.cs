using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace MoonDisplay;

/// <summary>Tekent het tray-icoon: een monitortje waarvan het scherm de status kleurt.</summary>
public static class IconFactory
{
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);

    public static readonly Color Off = Color.FromArgb(120, 120, 128);
    public static readonly Color On = Color.FromArgb(46, 160, 67);
    public static readonly Color Streaming = Color.FromArgb(56, 132, 255);
    public static readonly Color Missing = Color.FromArgb(218, 54, 51);

    public static Icon Create(Color screen, bool playGlyph)
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);

            using var bezel = new SolidBrush(Color.FromArgb(32, 32, 36));
            using var light = new Pen(Color.FromArgb(220, 220, 225), 1.5f);
            using var path = Rounded(new RectangleF(1.5f, 3.5f, 29, 20), 3);
            g.FillPath(bezel, path);
            g.DrawPath(light, path);

            using var scr = new SolidBrush(screen);
            g.FillRectangle(scr, 4.5f, 6.5f, 23, 14);

            g.FillRectangle(bezel, 13, 24, 6, 3);
            g.FillRectangle(bezel, 8, 27, 16, 3);
            g.DrawRectangle(light, 8, 27, 16, 3);

            using var white = new SolidBrush(Color.White);
            if (playGlyph)
                g.FillPolygon(white, new[] { new PointF(13, 9), new PointF(21, 13.5f), new PointF(13, 18) });
            else
            {
                // maansikkel
                g.FillEllipse(white, 11, 8, 10, 10);
                g.FillEllipse(scr, 14, 7, 9, 9);
            }
        }
        IntPtr h = bmp.GetHicon();
        var icon = (Icon)Icon.FromHandle(h).Clone();
        try { DestroyIcon(h); } catch { }
        return icon;
    }

    static GraphicsPath Rounded(RectangleF r, float rad)
    {
        var p = new GraphicsPath();
        float d = rad * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
}
