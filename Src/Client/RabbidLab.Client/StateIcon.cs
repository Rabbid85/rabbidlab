using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace RabbidLab.Client;

/// <summary>the lab's mark with a dot for the state, next to the clock and in the taskbar</summary>
internal sealed class StateIcon : IDisposable
{
    private static readonly Color DotEdge = Color.FromArgb(0x1C, 0x1E, 0x26);

    private readonly IntPtr handle;

    public StateIcon(Theme theme, string tone)
    {
        // twice as big, so it stays sharp when Windows scales it
        var size = Math.Max(16, SystemInformation.SmallIconSize.Width) * 2;
        using var picture = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (var canvas = Graphics.FromImage(picture))
        {
            Shapes.Smooth(canvas);
            canvas.Clear(Color.Transparent);
            LabMark.Draw(canvas, new RectangleF(0, 0, size, size), theme.AccentSoft);

            var width = size * 0.42f;
            var circle = new RectangleF(size - width, size - width, width, width);
            using var edge = new SolidBrush(DotEdge);
            using var dot = new SolidBrush(theme.ColorOf(tone));
            canvas.FillEllipse(edge, circle);
            canvas.FillEllipse(dot, RectangleF.Inflate(circle, -size * 0.06f, -size * 0.06f));
        }

        handle = picture.GetHicon();
        Icon = Icon.FromHandle(handle);
    }

    public Icon Icon { get; }

    // Icon.FromHandle leaves the handle to us
    public void Dispose()
    {
        Icon.Dispose();
        DestroyIcon(handle);
    }

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr icon);
}
