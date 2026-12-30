using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace RabbidLab.Client;

/// <summary>what every window we draw ourselves is made of</summary>
internal static class Shapes
{
    public static void Smooth(Graphics graphics)
    {
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
        graphics.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
    }

    public static GraphicsPath Rounded(RectangleF box, float radius)
    {
        var path = new GraphicsPath();
        var corner = Math.Min(radius * 2, Math.Min(box.Width, box.Height));
        if (corner <= 0.5f)
        {
            path.AddRectangle(box);
            return path;
        }

        path.AddArc(box.X, box.Y, corner, corner, 180, 90);
        path.AddArc(box.Right - corner, box.Y, corner, corner, 270, 90);
        path.AddArc(box.Right - corner, box.Bottom - corner, corner, corner, 0, 90);
        path.AddArc(box.X, box.Bottom - corner, corner, corner, 90, 90);
        path.CloseFigure();
        return path;
    }

    public static void Fill(Graphics graphics, RectangleF box, float radius, Color fill)
    {
        using var path = Rounded(box, radius);
        using var brush = new SolidBrush(fill);
        graphics.FillPath(brush, path);
    }

    public static void Fill(Graphics graphics, RectangleF box, float radius, Color fill, Pen line)
    {
        using var path = Rounded(box, radius);
        using var brush = new SolidBrush(fill);
        graphics.FillPath(brush, path);
        graphics.DrawPath(line, path);
    }
}
