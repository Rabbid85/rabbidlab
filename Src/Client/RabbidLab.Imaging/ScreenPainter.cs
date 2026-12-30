using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Linq;

namespace RabbidLab.Imaging;

/// <summary>draws the screen: Rabbid Lab imaging, the title and the lines under it, all in the middle</summary>
internal static class ScreenPainter
{
    private sealed class TextBlock(string text, Font font, Brush brush, float spaceAfter)
    {
        public string Text { get; } = text;
        public Font Font { get; } = font;
        public Brush Brush { get; } = brush;
        public float SpaceAfter { get; } = spaceAfter;
        public float Height { get; set; }
    }

    public static void Draw(Graphics graphics, Size size, Status status)
    {
        graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        var screen = new Rectangle(Point.Empty, size);
        using var background = new LinearGradientBrush(screen, Color.FromArgb(19, 58, 107), Color.FromArgb(10, 26, 51), 65f);
        graphics.FillRectangle(background, screen);

        var scale = Math.Max(1f, size.Height / 768f);
        using var smallFont = new Font("Segoe UI", 15 * scale, FontStyle.Bold, GraphicsUnit.Pixel);
        using var titleFont = new Font("Segoe UI", 34 * scale, FontStyle.Bold, GraphicsUnit.Pixel);
        using var lineFont = new Font("Segoe UI", 18 * scale, GraphicsUnit.Pixel);
        using var smallBrush = new SolidBrush(Color.FromArgb(191, 211, 242));
        using var lineBrush = new SolidBrush(Color.FromArgb(201, 214, 236));
        List<TextBlock> blocks =
        [
            new("Rabbid Lab imaging", smallFont, smallBrush, 14 * scale),
            new(status.Title, titleFont, Brushes.White, 12 * scale),
        ];
        foreach (var line in status.Lines.Where(line => line.Length > 0))
        {
            blocks.Add(new TextBlock(line, lineFont, lineBrush, 6 * scale));
        }

        DrawCentered(graphics, size, Math.Min(size.Width * 0.86f, 860 * scale), blocks);
    }

    /// <summary>one screen as a PNG, without a window</summary>
    public static void SavePicture(string file, Status status, int width, int height)
    {
        using var bitmap = new Bitmap(width, height);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            Draw(graphics, bitmap.Size, status);
        }

        bitmap.Save(file, ImageFormat.Png);
    }

    private static void DrawCentered(Graphics graphics, Size size, float width, List<TextBlock> blocks)
    {
        using var centered = new StringFormat
        {
            Alignment = StringAlignment.Center,
        };
        foreach (var block in blocks)
        {
            block.Height = graphics.MeasureString(block.Text, block.Font, (int) width, centered).Height;
        }

        var x = (size.Width - width) / 2;
        var y = (size.Height - blocks.Sum(block => block.Height + block.SpaceAfter)) / 2;
        foreach (var block in blocks)
        {
            graphics.DrawString(block.Text, block.Font, block.Brush, new RectangleF(x, y, width, block.Height + 2), centered);
            y += block.Height + block.SpaceAfter;
        }
    }
}
