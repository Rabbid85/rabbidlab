using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace RabbidLab.Imaging;

/// <summary>The whole screen of a new computer in Windows PE: Rabbid Lab imaging, what is happening, and the lines under it, in the middle.</summary>
internal sealed class Screen : Form
{
    private readonly CancellationTokenSource stop = new();
    private readonly Media media;
    private Say say = new("Starting", "Connecting to the network.");

    public Screen(Media media)
    {
        this.media = media;
        (Text, FormBorderStyle, WindowState, BackColor, DoubleBuffered, KeyPreview) = ("Rabbid Lab imaging", FormBorderStyle.None, FormWindowState.Maximized, Color.FromArgb(10, 26, 51), true, true);
        SetStyle(ControlStyles.ResizeRedraw, true);
        Cursor.Hide();
        // Closing the window would restart the computer.
        FormClosing += (_, e) => e.Cancel = e.CloseReason == CloseReason.UserClosing;
        Shown += async (_, _) => await Go();
    }

    private void Show(Say now)
    {
        if (InvokeRequired)
        {
            BeginInvoke(new Action(() => Show(now)));
        }
        else if (now.Title != say.Title || !now.Lines.SequenceEqual(say.Lines))
        {
            say = now;
            Invalidate();
        }
    }

    private async Task Go()
    {
        // A reference computer that restarted to be captured (DiskCapture.cs), not a new one.
        using (var capture = await Task.Run(() => DiskCapture.Find(media)))
        {
            if (capture is not null)
            {
                var (end, done) = await Task.Run(() => capture.Run(Show, stop.Token));
                Show(end);
                if (done)
                {
                    await Task.Delay(10000);
                    await Task.Run(() => DiskCapture.Tool("wpeutil.exe", "shutdown", _ => { }));
                }
                return;
            }
        }
        // A computer that a job reimages, with its token on its own drive.
        if (await Task.Run(() => DiskInstall.Find(media)) is { } again && await Install(again))
        {
            return;
        }
        using var link = await Task.Run(() => new Link(media, ThisComputer.Read()));
        while (!stop.IsCancellationRequested)
        {
            var now = await Task.Run(() => link.Round(stop.Token));
            Show(now);
            if (now.Over)
            {
                return;
            }
            if (now.Token is { } token)
            {
                if (await Install(new DiskInstall(media, token)))
                {
                    return;
                }
                link.Again();
                continue;
            }
            await Task.Delay(now.Waiting ? 5000 : 4000);
        }
    }

    // Installs Windows. False when it failed with no Windows to go back to: this computer goes back to waiting in Rabbid Lab, which shows why.
    private async Task<bool> Install(DiskInstall install)
    {
        using (install)
        {
            var (end, restart) = await Task.Run(() => install.Run(Show, stop.Token));
            Show(end);
            await Task.Delay(restart ? 15000 : 30000);
            if (restart)
            {
                await Task.Run(() => DiskCapture.Tool("wpeutil.exe", "reboot", _ => { }));
            }
            return restart;
        }
    }

    protected override void OnPaint(PaintEventArgs e) => Draw(e.Graphics, ClientSize, say);

    private static void Draw(Graphics g, Size size, Say say)
    {
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        using (var back = new LinearGradientBrush(new Rectangle(Point.Empty, size), Color.FromArgb(19, 58, 107), Color.FromArgb(10, 26, 51), 65f))
        {
            g.FillRectangle(back, new Rectangle(Point.Empty, size));
        }
        var unit = Math.Max(1f, size.Height / 768f);
        using var small = new Font("Segoe UI", 15 * unit, FontStyle.Bold, GraphicsUnit.Pixel);
        using var big = new Font("Segoe UI", 34 * unit, FontStyle.Bold, GraphicsUnit.Pixel);
        using var text = new Font("Segoe UI", 18 * unit, GraphicsUnit.Pixel);
        using var middle = new StringFormat { Alignment = StringAlignment.Center };
        using var pale = new SolidBrush(Color.FromArgb(191, 211, 242));
        using var line = new SolidBrush(Color.FromArgb(201, 214, 236));
        var width = Math.Min(size.Width * 0.86f, 860 * unit);
        var parts = new[] { ("Rabbid Lab imaging", small, (Brush) pale, 14 * unit), (say.Title, big, Brushes.White, 12 * unit) }
            .Concat(say.Lines.Where(l => l.Length > 0).Select(l => (l, text, (Brush) line, 6 * unit)))
            .Select(p => (p.Item1, p.Item2, p.Item3, p.Item4, Height: g.MeasureString(p.Item1, p.Item2, (int) width, middle).Height)).ToList();
        var y = (size.Height - parts.Sum(p => p.Height + p.Item4)) / 2;
        foreach (var (words, font, brush, after, height) in parts)
        {
            g.DrawString(words, font, brush, new RectangleF((size.Width - width) / 2, y, width, height + 2), middle);
            y += height + after;
        }
    }

    /// <summary>One screen as a PNG, without a window.</summary>
    public static void Picture(string file, Say say, string size)
    {
        var s = size.Split('x').Select(int.Parse).ToArray();
        using var bitmap = new Bitmap(s[0], s[1]);
        using (var g = Graphics.FromImage(bitmap))
        {
            Draw(g, bitmap.Size, say);
        }
        bitmap.Save(file, ImageFormat.Png);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            stop.Dispose();
        }
        base.Dispose(disposing);
    }
}
