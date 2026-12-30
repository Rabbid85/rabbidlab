using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace RabbidLab.Client;

/// <summary>a window that draws everything itself, laid out for 96 dpi and scaled to the screen it's on</summary>
internal abstract class DrawnWindow : Form
{
    protected static readonly Color CloseRed = Color.FromArgb(0xC4, 0x2B, 0x1C);

    private const int NonClientMouseDown = 0xA1;
    private const int TitleBar = 2;

    private readonly List<Spot> spots = new();
    private readonly List<Font> fonts = new();

    protected DrawnWindow(Theme theme)
    {
        Theme = theme;
        SetStyle(
            ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw,
            true);
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        KeyPreview = true;
    }

    protected Theme Theme { get; set; }

    /// <summary>1 on a 96 dpi screen</summary>
    protected float Zoom { get; set; } = 1f;

    /// <summary>only while painting</summary>
    protected Graphics Canvas { get; private set; } = null!;

    protected Font TextFont { get; private set; } = null!;
    protected Font BoldFont { get; private set; } = null!;
    protected Font DetailFont { get; private set; } = null!;
    protected Font SmallFont { get; private set; } = null!;

    /// <summary>id of what the mouse is over</summary>
    protected string? Hovered { get; private set; }

    protected string? Pressed { get; private set; }

    protected abstract void ScaleTo(int dpi, Point? corner = null);

    protected abstract void DrawContent();

    protected virtual void HoverChanged(Point mouse)
    {
    }

    // never bigger than the screen
    protected static float ZoomFor(int dpi, Rectangle screen, float width, float height)
    {
        var wanted = dpi <= 0 ? 1f : dpi / 96f;
        return Math.Min(wanted, Math.Min(screen.Width * 0.94f / width, screen.Height * 0.94f / height));
    }

    /// <summary>makes the fonts again for the current zoom, use is where the new ones go in</summary>
    protected void RenewFonts(Action use)
    {
        var old = fonts.ToList();
        fonts.Clear();

        TextFont = NewFont("Segoe UI", 13);
        BoldFont = NewFont("Segoe UI Semibold", 13);
        DetailFont = NewFont("Segoe UI", 12.5f);
        SmallFont = NewFont("Segoe UI", 12);
        use();

        old.ForEach(font => font.Dispose());
    }

    protected Font NewFont(string face, float pixels)
    {
        var font = new Font(face, pixels * Zoom, FontStyle.Regular, GraphicsUnit.Pixel);
        fonts.Add(font);
        return font;
    }

    protected RectangleF Scaled(float x, float y, float width, float height) => new(x * Zoom, y * Zoom, width * Zoom, height * Zoom);

    /// <summary>somewhere to click, the last one added is on top</summary>
    protected void AddSpot(RectangleF area, string id, Action click) => spots.Add(new Spot(area, id, click));

    protected void WriteLine(string text, Font font, Color color, RectangleF area, TextFormatFlags flags = TextFormatFlags.Left) =>
        Write(text, font, color, area, flags | TextFormatFlags.SingleLine);

    protected void WriteWrapped(string text, Font font, Color color, RectangleF area, TextFormatFlags flags = TextFormatFlags.Left) =>
        Write(text, font, color, area, flags | TextFormatFlags.WordBreak);

    private void Write(string text, Font font, Color color, RectangleF area, TextFormatFlags flags)
    {
        const TextFormatFlags always = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;
        TextRenderer.DrawText(Canvas, text, font, Rectangle.Round(area), color, flags | always);
    }

    /// <summary>before zoom, like everything we lay out</summary>
    protected float WidthOf(string text, Font font)
    {
        const TextFormatFlags flags = TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;
        return TextRenderer.MeasureText(Canvas, text, font, Size.Empty, flags).Width / Zoom;
    }

    protected float WrappedHeightOf(string text, Font font, float width)
    {
        const TextFormatFlags flags = TextFormatFlags.WordBreak | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;
        var room = new Size((int) (width * Zoom), int.MaxValue);
        return TextRenderer.MeasureText(Canvas, text, font, room, flags).Height / Zoom;
    }

    protected void DrawButtonBox(RectangleF area, Color fill, bool isPrimary)
    {
        if (isPrimary)
        {
            Shapes.Fill(Canvas, area, 8 * Zoom, fill);
            return;
        }

        using var line = new Pen(Theme.ButtonLine, Zoom);
        Shapes.Fill(Canvas, area, 8 * Zoom, fill, line);
    }

    /// <summary>minimize or close, at the top right</summary>
    protected void DrawTitleButton(RectangleF area, string id, string icon, Action click)
    {
        var isClose = id == "close";
        var isHovered = Hovered == id;
        if (isHovered)
        {
            Shapes.Fill(Canvas, area, 6 * Zoom, isClose ? CloseRed : Theme.Hover);
        }

        var place = new RectangleF(area.X + 10 * Zoom, area.Y + 8 * Zoom, 14 * Zoom, 14 * Zoom);
        Icons.Draw(Canvas, icon, place, isClose && isHovered ? Color.White : Theme.Soft, 1.4f);
        AddSpot(area, id, click);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Canvas = e.Graphics;
        Shapes.Smooth(Canvas);
        spots.Clear();
        Canvas.Clear(Theme.Background);

        DrawContent();

        using var edge = new Pen(Theme.Edge, Math.Max(1, Zoom));
        Canvas.DrawRectangle(edge, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
    }

    protected override void WndProc(ref Message message)
    {
        if (message.Msg == ScreenDpi.ChangedMessage)
        {
            var (dpi, corner) = ScreenDpi.Read(message);
            ScaleTo(dpi, corner);
            message.Result = IntPtr.Zero;
            return;
        }

        base.WndProc(ref message);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Look.Rounded(Handle);

        // made for the main screen, but it may open on another one
        var dpi = ScreenDpi.Of(Handle);
        if (dpi > 0 && dpi != ScreenDpi.AtStart)
        {
            ScaleTo(dpi);
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var spot = SpotAt(e.Location);
        Cursor = spot is null ? Cursors.Default : Cursors.Hand;
        Hover(spot?.Id, e.Location);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        Hover(null, Point.Empty);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left)
        {
            return;
        }

        if (SpotAt(e.Location) is { } spot)
        {
            Pressed = spot.Id;
            Invalidate();
            return;
        }

        // no title bar, so you can drag it by anything that isn't a button
        ReleaseCapture();
        SendMessage(Handle, NonClientMouseDown, (IntPtr) TitleBar, IntPtr.Zero);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        var pressed = Pressed;
        Pressed = null;
        Invalidate();

        if (SpotAt(e.Location) is { } spot && spot.Id == pressed)
        {
            spot.Click();
        }
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            fonts.ForEach(font => font.Dispose());
        }
    }

    private void Hover(string? id, Point mouse)
    {
        if (id == Hovered)
        {
            return;
        }

        Hovered = id;
        Invalidate();
        HoverChanged(mouse);
    }

    private Spot? SpotAt(Point mouse) => spots.LastOrDefault(spot => spot.Area.Contains(mouse));

    private sealed class Spot
    {
        public Spot(RectangleF area, string id, Action click)
        {
            Area = area;
            Id = id;
            Click = click;
        }

        public RectangleF Area { get; }
        public string Id { get; }
        public Action Click { get; }
    }

    [DllImport("user32.dll")]
    private static extern bool ReleaseCapture();

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr first, IntPtr second);
}
