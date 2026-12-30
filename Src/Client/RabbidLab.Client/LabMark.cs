using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;

namespace RabbidLab.Client;

/// <summary>the lab's own icon, or Rabbid Lab's R when it has none</summary>
internal static class LabMark
{
    private static Bitmap? icon;
    private static DateTime iconSaved;

    public static void Draw(Graphics graphics, RectangleF square, Color accent)
    {
        if (Icon() is { } own)
        {
            DrawInside(graphics, own, square);
        }
        else
        {
            DrawR(graphics, square, accent);
        }
    }

    // the service saves it as lab-icon.png
    private static Bitmap? Icon()
    {
        try
        {
            var file = Logbook.IconFile;
            if (!File.Exists(file))
            {
                icon?.Dispose();
                icon = null;
                return null;
            }

            var saved = File.GetLastWriteTimeUtc(file);
            if (icon is null || saved != iconSaved)
            {
                using var bytes = new MemoryStream(File.ReadAllBytes(file));
                using var image = Image.FromStream(bytes);
                icon?.Dispose();
                icon = new Bitmap(image);
                iconSaved = saved;
            }

            return icon;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or OutOfMemoryException)
        {
            return null;
        }
    }

    private static void DrawInside(Graphics graphics, Image image, RectangleF square)
    {
        var scale = Math.Min(square.Width / image.Width, square.Height / image.Height);
        var width = image.Width * scale;
        var height = image.Height * scale;
        var left = square.X + (square.Width - width) / 2;
        var top = square.Y + (square.Height - height) / 2;
        graphics.DrawImage(image, new RectangleF(left, top, width, height));
    }

    // same numbers as data-brand-mark in index.html
    private static void DrawR(Graphics graphics, RectangleF square, Color accent)
    {
        var unit = square.Width / 64f;
        Shapes.Fill(graphics, square, 15 * unit, Color.FromArgb(0x0B, 0x0C, 0x14));

        PointF At(float x, float y) => new(square.X + (10 + x * 0.9f) * unit, square.Y + (14 + y * 0.9f) * unit);
        float Size(float size) => size * 0.9f * unit;

        using var white = new SolidBrush(Color.FromArgb(0xF2, 0xF3, 0xFA));
        graphics.FillRectangle(white, At(0, 0).X, At(0, 0).Y, Size(11), Size(40));

        using (var bowl = new GraphicsPath(FillMode.Alternate))
        {
            bowl.AddLine(At(0, 0), At(18, 0));
            bowl.AddArc(At(5, 0).X, At(5, 0).Y, Size(26), Size(26), 270, 180);
            bowl.AddLine(At(18, 26), At(0, 26));
            bowl.CloseFigure();
            bowl.AddLine(At(11, 9), At(11, 17));
            bowl.AddLine(At(11, 17), At(18, 17));
            bowl.AddArc(At(14, 9).X, At(14, 9).Y, Size(8), Size(8), 90, -180);
            bowl.CloseFigure();
            graphics.FillPath(white, bowl);
        }

        graphics.FillPolygon(white, new[] { At(13, 22), At(24, 22), At(33, 40), At(22, 40) });

        var dot = new RectangleF(square.X + 44 * unit, square.Y + 39 * unit, 11 * unit, 11 * unit);
        Shapes.Fill(graphics, dot, 1.5f * unit, accent);
    }
}
