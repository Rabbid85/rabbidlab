using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using RabbidLab.Shared;

namespace RabbidLab.Client;

/// <summary>Screenshot tool: one screen of the signed-in user. The service (SYSTEM, session 0) can't see a screen, so it starts this exe in the user's session (AsUser), reads the picture from their temp folder and sends it. Nothing is kept. The user then sees a note that IT took one.</summary>
internal static class Screenshot
{
    public const string Note = "Your IT team took a picture of this screen.";
    private const int Widest = 1920;
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(20);

    public static bool Is(AccountOrder order) => order.Action == AccountOrder.Screen;

    /// <summary>FullName: whose screen (DOMAIN\name, or whoever is signed in). Space: screen index from 0, left to right.</summary>
    public static AccountAnswer Do(AccountOrder order)
    {
        if (Machine.SessionOf(order.FullName) is not { } session)
        {
            return AccountAnswer.Failed(order.Id, string.IsNullOrWhiteSpace(order.FullName) ? $"Nobody is signed in to {Machine.Name}, so there is no screen to take." : $"{order.FullName} is not signed in to {Machine.Name} now.");
        }
        using var theirs = AsUser.Open(session, out var problem);
        if (theirs is null)
        {
            return AccountAnswer.Failed(order.Id, problem ?? $"Could not take a screenshot on {Machine.Name}.");
        }
        // Their temp folder is theirs: everything in it is done as them (As), never as SYSTEM.
        var work = Path.Combine(theirs.Temp, "RabbidLab-" + Guid.NewGuid().ToString("N"));
        try
        {
            AsUser.As(theirs, () => Directory.CreateDirectory(work));
            var index = int.TryParse(order.Space, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : 0;
            var ran = AsUser.Run(theirs, $"\"{Application.ExecutablePath}\" --screenshot \"{work}\" {index}", theirs.Profile, Limit);
            var (shot, screens, wrong) = (Path.Combine(work, "shot.jpg"), Path.Combine(work, "screens.txt"), Path.Combine(work, "error.txt"));
            var (bytes, about, said) = AsUser.As(theirs, () => (AsUser.ReadAtMost(shot, Largest), Text(screens), Text(wrong)));
            if (ran.Error is not null || bytes is null)
            {
                return AccountAnswer.Failed(order.Id, ran.Error ?? (ran.Late ? "Taking the screenshot did not finish in time." : said.Length > 0 ? $"Windows on {Machine.Name} did not give the picture: {said.TrimEnd('.')}." : "The screen could not be taken. It may be locked."));
            }
            var picture = Convert.ToBase64String(bytes);
            if (order.Description == "note")
            {
                AsUser.Start(theirs, $"\"{Application.ExecutablePath}\" --it-note", theirs.Profile);
            }
            return new AccountAnswer { Ok = true, Detail = picture, State = about };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return AccountAnswer.Failed(order.Id, $"Could not take a screenshot on {Machine.Name}: {e.Message.Trim()}");
        }
        finally
        {
            AsUser.As(theirs, () =>
            {
                try
                {
                    Directory.Delete(work, recursive: true);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    // Left in their temp folder; Windows clears it in time.
                }
                return true;
            });
        }
    }

    // A 1920-wide JPEG is well under this.
    private const long Largest = 16 * 1024 * 1024;

    // A short note the helper left, as that person (As); empty when there is none.
    private static string Text(string file) => AsUser.ReadAtMost(file, 4096) is { } bytes ? System.Text.Encoding.UTF8.GetString(bytes).Trim() : "";

    // --- In the user's session (--screenshot folder index) ---
    /// <summary>Saves screen index (left to right) to folder\shot.jpg, max 1920 wide, and the screen count and sizes to screens.txt.</summary>
    public static int Take(string folder, string index)
    {
        Sharp();
        try
        {
            var screens = Screen.AllScreens.OrderBy(s => s.Bounds.X).ThenBy(s => s.Bounds.Y).ToArray();
            var i = int.TryParse(index, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n < screens.Length ? n : 0;
            var b = screens[i].Bounds;
            using var whole = new Bitmap(b.Width, b.Height, PixelFormat.Format24bppRgb);
            using (var g = Graphics.FromImage(whole))
            {
                g.CopyFromScreen(b.Left, b.Top, 0, 0, b.Size, CopyPixelOperation.SourceCopy);
            }
            using var sent = b.Width <= Widest ? (Bitmap) whole.Clone() : Smaller(whole, Widest);
            Save(sent, Path.Combine(folder, "shot.jpg"), 80);
            File.WriteAllText(Path.Combine(folder, "screens.txt"), string.Join("|", screens.Length, i, b.Width, b.Height));
            return 0;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or ExternalException or ArgumentException or IOException)
        {
            File.WriteAllText(Path.Combine(folder, "error.txt"), e.Message);
            return 1;
        }
    }

    private static Bitmap Smaller(Bitmap from, int wide)
    {
        var high = (int) Math.Round((double) from.Height * wide / from.Width);
        var to = new Bitmap(wide, high, PixelFormat.Format24bppRgb);
        using var g = Graphics.FromImage(to);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.DrawImage(from, 0, 0, wide, high);
        return to;
    }

    private static void Save(Bitmap picture, string file, long quality)
    {
        var jpeg = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
        using var settings = new EncoderParameters(1);
        settings.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, quality);
        picture.Save(file, jpeg, settings);
    }

    // --- The note in the corner (--it-note) ---
    /// <summary>A small note at the foot of the main screen, over everything, for six seconds. It takes no focus.</summary>
    public static int Tell()
    {
        Sharp();
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        using var note = new NoteWindow();
        Application.Run(note);
        return 0;
    }

    private sealed class NoteWindow : Form
    {
        private readonly Timer gone = new() { Interval = 6000 };

        public NoteWindow()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            BackColor = Color.FromArgb(32, 32, 32);
            ForeColor = Color.White;
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Segoe UI", 10f);
            Padding = new Padding(16, 12, 16, 12);
            var said = new Label { Text = Note, AutoSize = true, MaximumSize = new Size(320, 0), Dock = DockStyle.Fill, ForeColor = Color.White };
            Controls.Add(said);
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            gone.Tick += (_, _) => Close();
            Click += (_, _) => Close();
            said.Click += (_, _) => Close();
        }

        protected override bool ShowWithoutActivation => true;

        protected override CreateParams CreateParams
        {
            get
            {
                const int toolWindow = 0x80;
                const int noActivate = 0x08000000;
                var p = base.CreateParams;
                p.ExStyle |= toolWindow | noActivate;
                return p;
            }
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            var area = Screen.PrimaryScreen.WorkingArea;
            Location = new Point(area.Right - Width - 16, area.Bottom - Height - 16);
            gone.Start();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                gone.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    // Real pixels on scaled screens, so the picture is the whole screen and the note sits in its corner.
    private static void Sharp()
    {
        try
        {
            if (SetProcessDpiAwarenessContext(new IntPtr(-4)))
            {
                return;
            }
        }
        catch (EntryPointNotFoundException)
        {
            // Windows before 10, version 1703.
        }
        SetProcessDPIAware();
    }

    [DllImport("user32.dll")]
    private static extern bool SetProcessDpiAwarenessContext(IntPtr value);

    [DllImport("user32.dll")]
    private static extern bool SetProcessDPIAware();
}
