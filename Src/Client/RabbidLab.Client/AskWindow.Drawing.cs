using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using System.Windows.Forms;

namespace RabbidLab.Client;

/// <summary>how it's laid out: the two boxes, the pictures two in a row, then Cancel and Send</summary>
internal sealed partial class AskWindow
{
    private const float WindowWidth = 580;
    private const float PicturesTop = 360;
    private const float PictureWidth = (WindowWidth - 56 - 14) / 2;
    private const float PictureHeight = PictureWidth * 9 / 16;
    private const float RowHeight = PictureHeight + 30;

    private const TextFormatFlags Centered = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter;

    private RectangleF picturesArea;

    private float WindowHeight => ButtonsTop + 38 + 26;

    private float RowsHeight => (float) Math.Ceiling(pictures.Count / 2.0) * RowHeight;

    private float ButtonsTop
    {
        get
        {
            if (mode == Never)
            {
                return PicturesTop + 8;
            }

            var tick = mode == WhenTicked ? 30 : 0;
            return PicturesTop + 24 + RowsHeight + tick + 8;
        }
    }

    protected override void DrawContent()
    {
        LabMark.Draw(Canvas, Scaled(18, 15, 16, 16), Theme.AccentSoft);
        WriteLine("Ask IT for help", DetailFont, Theme.Soft, Scaled(42, 14, 300, 18));
        DrawTitleButton(Scaled(WindowWidth - 46, 8, 34, 30), "close", "close", Close);

        WriteLine("Ask IT for help", headingFont, Theme.Heading, Scaled(28, 48, 400, 30));
        WriteLine("Your IT team gets this with this computer's details.", TextFont, Theme.Muted, Scaled(28, 88, WindowWidth - 56, 20));
        DrawFields();
        if (mode != Never)
        {
            DrawPictures();
        }

        DrawButton("Cancel", "cancel", Scaled(WindowWidth - 28 - 84 - 8 - 90, ButtonsTop, 90, 38), Close);
        DrawSendButton(Scaled(WindowWidth - 28 - 84, ButtonsTop, 84, 38));
    }

    private void DrawFields()
    {
        WriteLine("Title", TextFont, Theme.Soft, Scaled(28, 122, 200, 20));
        DrawFrame(Scaled(28, 146, WindowWidth - 56, 40), titleBox, problem is not null);
        if (problem is not null)
        {
            WriteLine(problem, SmallFont, Theme.Bad, Scaled(28, 192, WindowWidth - 56, 18));
        }

        const string label = "More detail";
        var besideLabel = 28 + WidthOf(label + " ", TextFont);
        WriteLine(label, TextFont, Theme.Soft, Scaled(28, 212, 100, 20));
        WriteLine("(if you want)", SmallFont, Theme.Muted, Scaled(besideLabel, 213, 120, 20));
        DrawFrame(Scaled(28, 232, WindowWidth - 56, 112), detailBox, isWrong: false);
    }

    private void DrawFrame(RectangleF area, TextBox box, bool isWrong)
    {
        var color = box.Focused ? Theme.Accent : Theme.ButtonLine;
        using var line = new Pen(isWrong ? Theme.Bad : color, Zoom);
        Shapes.Fill(Canvas, area, 8 * Zoom, Theme.Card, line);
    }

    private void DrawPictures()
    {
        WriteLine("Pictures of your screens", TextFont, Theme.Soft, Scaled(28, PicturesTop, 300, 20));
        WriteLine(Progress(), SmallFont, Theme.Muted, Scaled(WindowWidth - 228, PicturesTop + 1, 200, 18), TextFormatFlags.Right);

        var y = PicturesTop + 24;
        if (mode == WhenTicked)
        {
            DrawTick(y);
            y += 30;
        }

        picturesArea = Scaled(28, y, WindowWidth - 56, RowsHeight);
        for (var i = 0; i < pictures.Count; i++)
        {
            var column = i % 2;
            var row = i / 2;
            DrawPicture(pictures[i], i, 28 + column * (PictureWidth + 14), y + row * RowHeight);
        }
    }

    private string Progress()
    {
        if (IsWaiting)
        {
            return "Taking them…";
        }

        var added = withPictures ? pictures.Count(picture => picture.Thumbnail is not null) : 0;
        return added == 0 ? "Not added" : $"{added} added";
    }

    private void DrawTick(float y)
    {
        var box = Scaled(28, y + 2, 16, 16);
        using (var line = new Pen(withPictures ? Theme.Accent : Theme.ButtonLine, Zoom))
        {
            Shapes.Fill(Canvas, box, 4 * Zoom, withPictures ? Theme.Accent : Theme.Card, line);
        }
        if (withPictures)
        {
            Icons.Draw(Canvas, "check", new RectangleF(box.X + 1 * Zoom, box.Y + 1 * Zoom, 14 * Zoom, 14 * Zoom), Color.White, 2.4f);
        }

        WriteLine("Add pictures of my screens", TextFont, Theme.Soft, Scaled(52, y, 300, 20));
        AddSpot(Scaled(24, y - 2, 260, 24), "tick", () =>
        {
            withPictures = !withPictures;
            Invalidate();
        });
    }

    private void DrawPicture(HelpPicture picture, int index, float x, float y)
    {
        var area = Scaled(x, y, PictureWidth, PictureHeight);
        if (picture.IsLeftOut)
        {
            DrawAdd(picture, area, "add" + index);
            WriteLine("Add a picture", SmallFont, Theme.Muted, Scaled(x, y + PictureHeight + 6, 200, 18));
            return;
        }

        using (var frame = Shapes.Rounded(area, 6 * Zoom))
        using (var line = new Pen(Theme.ButtonLine, Zoom))
        {
            var before = Canvas.Save();
            Canvas.SetClip(frame);
            DrawInside(picture, area);
            Canvas.Restore(before);
            Canvas.DrawPath(line, frame);
        }

        WriteLine(picture.Name, SmallFont, Theme.Muted, Scaled(x, y + PictureHeight + 6, PictureWidth, 18), TextFormatFlags.EndEllipsis);
        if (mode == Always && picture.Thumbnail is not null)
        {
            DrawRemove(picture, Scaled(x + PictureWidth - 30, y + 6, 24, 24), "x" + index);
        }
    }

    private void DrawInside(HelpPicture picture, RectangleF area)
    {
        if (picture.Thumbnail is null)
        {
            DrawTaking(area);
            return;
        }

        DrawFading(picture.Thumbnail, area, DateTime.UtcNow - picture.CameIn);
        if (mode == WhenTicked && !withPictures)
        {
            using var dim = new SolidBrush(Color.FromArgb(150, Theme.Background));
            Canvas.FillRectangle(dim, area);
        }
    }

    private void DrawFading(Bitmap thumbnail, RectangleF area, TimeSpan age)
    {
        var strength = (float) (age.TotalMilliseconds / FadeTime.TotalMilliseconds);
        if (strength >= 1)
        {
            Canvas.DrawImage(thumbnail, area);
            return;
        }

        using var look = new ImageAttributes();
        look.SetColorMatrix(new ColorMatrix { Matrix33 = strength });
        Canvas.DrawImage(thumbnail, Rectangle.Round(area), 0, 0, thumbnail.Width, thumbnail.Height, GraphicsUnit.Pixel, look);
    }

    // a piece of the accent runs along the foot every 1.2 seconds
    private void DrawTaking(RectangleF area)
    {
        using var card = new SolidBrush(Theme.Card);
        using var track = new SolidBrush(Color.FromArgb(16, Theme.Heading));
        using var piece = new SolidBrush(Theme.Accent);

        Canvas.FillRectangle(card, area);
        WriteLine("Taking the picture…", SmallFont, Theme.Muted, area, Centered);

        var top = area.Bottom - 3 * Zoom;
        Canvas.FillRectangle(track, area.X, top, area.Width, 3 * Zoom);

        var progress = (float) (DateTime.UtcNow.TimeOfDay.TotalMilliseconds % 1200 / 1200);
        var width = area.Width * 0.35f;
        Canvas.FillRectangle(piece, area.X - width + progress * (area.Width + width), top, width, 3 * Zoom);
    }

    private void DrawRemove(HelpPicture picture, RectangleF area, string id)
    {
        using (var circle = new SolidBrush(Hovered == id ? CloseRed : Color.FromArgb(158, 0, 0, 0)))
        {
            Canvas.FillEllipse(circle, area);
        }

        Icons.Draw(Canvas, "close", new RectangleF(area.X + 6 * Zoom, area.Y + 6 * Zoom, 12 * Zoom, 12 * Zoom), Color.White);
        AddSpot(area, id, () =>
        {
            picture.LeaveOut();
            Invalidate();
        });
    }

    private void DrawAdd(HelpPicture picture, RectangleF area, string id)
    {
        var isHovered = Hovered == id;
        using (var frame = Shapes.Rounded(area, 6 * Zoom))
        using (var fill = new SolidBrush(Color.FromArgb(20, Theme.Accent)))
        using (var line = new Pen(isHovered ? Theme.Accent : Theme.ButtonLine, Zoom) { DashStyle = DashStyle.Dash })
        {
            if (isHovered)
            {
                Canvas.FillPath(fill, frame);
            }
            Canvas.DrawPath(line, frame);
        }

        using var plus = new Pen(isHovered ? Theme.Heading : Theme.Soft, 1.8f * Zoom)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
        };
        var x = area.X + area.Width / 2;
        var y = area.Y + area.Height / 2;
        var half = 11 * Zoom;
        Canvas.DrawLine(plus, x - half, y, x + half, y);
        Canvas.DrawLine(plus, x, y - half, x, y + half);
        AddSpot(area, id, () => OpenAddMenu(picture, area));
    }

    private void DrawButton(string label, string id, RectangleF area, Action click)
    {
        DrawButtonBox(area, Hovered == id ? Theme.Hover : Theme.Button, isPrimary: false);
        WriteLine(label, BoldFont, Theme.Heading, area, Centered);
        AddSpot(area, id, click);
    }

    private void DrawSendButton(RectangleF area)
    {
        const string id = "send";
        var fill = Hovered == id ? Theme.Mix(Theme.Accent, Color.White, 0.14f) : Theme.Accent;
        DrawButtonBox(area, fill, isPrimary: true);
        WriteLine(isSending || sendWhenTaken ? "Sending…" : "Send", BoldFont, Color.White, area, Centered);
        AddSpot(area, id, Send);
    }
}
