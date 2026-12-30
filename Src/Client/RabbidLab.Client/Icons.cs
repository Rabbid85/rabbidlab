using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace RabbidLab.Client;

/// <summary>the windows' icons, lines on a 24 by 24 grid like the console's</summary>
internal sealed class Icons : IDisposable
{
    private readonly Graphics graphics;
    private readonly RectangleF box;
    private readonly float unit;
    private readonly Pen pen;

    private Icons(Graphics graphics, RectangleF box, Color color, float width)
    {
        this.graphics = graphics;
        this.box = box;
        unit = box.Width / 24f;
        pen = new Pen(color, width * unit)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
            LineJoin = LineJoin.Round,
        };
    }

    public static void Draw(Graphics graphics, string name, RectangleF box, Color color, float width = 2f)
    {
        using var icon = new Icons(graphics, box, color, width);
        icon.Draw(name);
    }

    public void Dispose() => pen.Dispose();

    private void Draw(string name)
    {
        switch (name)
        {
            case "check":
                Line(6.5f, 12.5f, 10f, 16f, 17.5f, 8.5f);
                break;
            case "x":
                Line(7.5f, 7.5f, 16.5f, 16.5f);
                Line(16.5f, 7.5f, 7.5f, 16.5f);
                break;
            case "close":
                Line(6f, 6f, 18f, 18f);
                Line(18f, 6f, 6f, 18f);
                break;
            case "minus":
                Line(6f, 12f, 18f, 12f);
                break;
            case "clock":
                graphics.DrawEllipse(pen, box.X + 4 * unit, box.Y + 4 * unit, 16 * unit, 16 * unit);
                Line(12, 8, 12, 12, 14.6f, 13.6f);
                break;
            case "plug":
                DrawPlug();
                break;
            case "monitor":
                Box(3, 4, 18, 12, 2);
                Line(8, 20, 16, 20);
                Line(12, 16, 12, 20);
                break;
            case "shield":
                DrawShield();
                break;
            case "message":
                Box(4, 5, 16, 11, 3);
                Line(8, 16, 8, 19.5f, 12, 16);
                Line(8, 9.5f, 16, 9.5f);
                Line(8, 12.5f, 13, 12.5f);
                break;
            case "copy":
                Box(9, 9, 11, 11, 2);
                Line(15, 9, 15, 5.5f, 4.5f, 5.5f, 4.5f, 15, 9, 15);
                break;
            case "lock":
                Box(6, 11, 12, 9, 2);
                graphics.DrawArc(pen, box.X + 9 * unit, box.Y + 5 * unit, 6 * unit, 6 * unit, 180, 180);
                Line(9, 8, 9, 11);
                Line(15, 8, 15, 11);
                break;
            case "trash":
                Line(4, 7, 20, 7);
                Line(6, 7, 7, 20, 17, 20, 18, 7);
                Line(9, 7, 9, 4, 15, 4, 15, 7);
                break;
        }
    }

    private void DrawPlug()
    {
        Line(9, 4, 9, 8);
        Line(15, 4, 15, 8);

        using var body = new GraphicsPath();
        body.AddLine(At(7, 8), At(17, 8));
        body.AddLine(At(17, 8), At(17, 11));
        body.AddArc(box.X + 7 * unit, box.Y + 6 * unit, 10 * unit, 10 * unit, 0, 180);
        body.AddLine(At(7, 11), At(7, 8));
        graphics.DrawPath(pen, body);

        Line(12, 16, 12, 20);
    }

    private void DrawShield()
    {
        using var shield = new GraphicsPath();
        shield.AddLine(At(12, 3), At(19, 6));
        shield.AddLine(At(19, 6), At(19, 11));
        shield.AddBezier(At(19, 11), At(19, 15.5f), At(16, 19), At(12, 21));
        shield.AddBezier(At(12, 21), At(8, 19), At(5, 15.5f), At(5, 11));
        shield.AddLine(At(5, 11), At(5, 6));
        shield.CloseFigure();
        graphics.DrawPath(pen, shield);
    }

    private PointF At(float x, float y) => new(box.X + x * unit, box.Y + y * unit);

    // x, y, x, y and so on
    private void Line(params float[] numbers)
    {
        var points = new PointF[numbers.Length / 2];
        for (var i = 0; i < points.Length; i++)
        {
            points[i] = At(numbers[i * 2], numbers[i * 2 + 1]);
        }

        graphics.DrawLines(pen, points);
    }

    private void Box(float x, float y, float width, float height, float radius)
    {
        var area = new RectangleF(box.X + x * unit, box.Y + y * unit, width * unit, height * unit);
        using var path = Shapes.Rounded(area, radius * unit);
        graphics.DrawPath(pen, path);
    }
}
