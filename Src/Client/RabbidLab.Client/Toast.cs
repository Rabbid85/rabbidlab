using System;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace RabbidLab.Client;

/// <summary>our own notification next to the tray, in the client's colours</summary>
internal sealed class Toast : Form
{
    private const int ToolWindow = 0x80;
    private const int NoActivate = 0x08000000;

    private static Toast? shown;

    private readonly Theme theme;
    private readonly string title;
    private readonly string text;
    private readonly float zoom = ScreenDpi.AtStart / 96f;
    private readonly Timer timer = new() { Interval = 4200 };

    private Toast(Theme theme, string title, string text)
    {
        this.theme = theme;
        this.title = title;
        this.text = text;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        BackColor = theme.Side;
        ClientSize = new Size((int) (360 * zoom), (int) (76 * zoom));

        var screen = Screen.PrimaryScreen.WorkingArea;
        var margin = (int) (12 * zoom);
        Location = new Point(screen.Right - Width - margin, screen.Bottom - Height - margin);
        timer.Tick += (_, _) => FadeOut();
        Click += (_, _) => Close();
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var window = base.CreateParams;
            window.ExStyle |= ToolWindow | NoActivate;
            return window;
        }
    }

    /// <summary>one at a time, a new one takes the place of the last</summary>
    public static void Show(Theme theme, string title, string text)
    {
        shown?.Close();
        shown = new Toast(theme, title, text);
        shown.Show();
        shown.timer.Start();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Look.Rounded(Handle);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var canvas = e.Graphics;
        Shapes.Smooth(canvas);
        canvas.Clear(theme.Side);
        LabMark.Draw(canvas, Scaled(16, 16, 24, 24), theme.AccentSoft);

        const TextFormatFlags flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis;
        using var titleFont = new Font("Segoe UI Semibold", 13 * zoom, FontStyle.Regular, GraphicsUnit.Pixel);
        using var textFont = new Font("Segoe UI", 13 * zoom, FontStyle.Regular, GraphicsUnit.Pixel);
        var titleArea = Rectangle.Round(Scaled(52, 14, 296, 20));
        var textArea = Rectangle.Round(Scaled(52, 35, 296, 36));
        TextRenderer.DrawText(canvas, title, titleFont, titleArea, theme.Heading, flags | TextFormatFlags.SingleLine);
        TextRenderer.DrawText(canvas, text, textFont, textArea, theme.Soft, flags | TextFormatFlags.WordBreak);

        using var edge = new Pen(theme.Edge, Math.Max(1, zoom));
        canvas.DrawRectangle(edge, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        timer.Dispose();
        if (shown == this)
        {
            shown = null;
        }

        base.OnFormClosed(e);
    }

    private RectangleF Scaled(float x, float y, float width, float height) => new(x * zoom, y * zoom, width * zoom, height * zoom);

    private async void FadeOut()
    {
        timer.Stop();
        for (var strength = 1.0; strength > 0 && !IsDisposed; strength -= 0.1)
        {
            Opacity = strength;
            await Task.Delay(30);
        }

        Close();
    }
}
