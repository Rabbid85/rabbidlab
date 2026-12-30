using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace RabbidLab.Client;

/// <summary>Ask IT for help: a title, more detail and pictures of the screens. The service sends it</summary>
internal sealed partial class AskWindow : DrawnWindow
{
    private const string Always = "all";
    private const string Never = "never";
    private const string WhenTicked = "ask";

    private const int CueBannerMessage = 0x1501;
    private const uint ShownInCaptures = 0;
    private const uint LeftOutOfCaptures = 0x11;

    private static readonly TimeSpan FadeTime = TimeSpan.FromMilliseconds(350);

    private readonly string mode;
    private readonly List<HelpPicture> pictures;
    private readonly List<Fact> facts;
    private readonly Action<string, string> toast;
    private readonly TextBox titleBox = new() { BorderStyle = BorderStyle.None, MaxLength = 80 };
    private readonly TextBox detailBox = new() { BorderStyle = BorderStyle.None, Multiline = true, MaxLength = 2000, AcceptsReturn = true };
    private readonly System.Windows.Forms.Timer animation = new() { Interval = 50 };

    private bool withPictures;
    private bool isSending;
    private bool sendWhenTaken;
    private int captures;
    private string? problem;
    private Font headingFont = null!;

    /// <summary>mode is the lab's setting for pictures: all, ask or never</summary>
    public AskWindow(Theme theme, string mode, List<Fact> facts, Action<string, string> toast) : base(theme)
    {
        this.mode = mode;
        this.facts = facts;
        this.toast = toast;
        pictures = mode == Never ? new List<HelpPicture>() : HelpPicture.OfScreens();
        withPictures = mode == Always;

        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        Text = "Ask IT for help";
        BackColor = theme.Background;
        AddBox(titleBox);
        AddBox(detailBox);
        ActiveControl = titleBox;

        titleBox.TextChanged += (_, _) => HideProblem();
        detailBox.TextChanged += (_, _) => ShowScrollBar();
        detailBox.HandleCreated += (_, _) => SetWindowTheme(detailBox.Handle, Theme.IsLight ? "Explorer" : "DarkMode_Explorer", null);
        animation.Tick += (_, _) => Animate();
        ScaleTo(ScreenDpi.AtStart);
    }

    private bool IsWaiting => pictures.Any(picture => picture.IsWaiting);

    protected override void ScaleTo(int dpi, Point? corner = null)
    {
        var place = corner is null ? Bounds : new Rectangle(corner.Value, Size);
        Zoom = ZoomFor(dpi, Screen.FromRectangle(place).WorkingArea, WindowWidth, WindowHeight);
        RenewFonts(() =>
        {
            headingFont = NewFont("Segoe UI Semibold", 21);
            titleBox.Font = TextFont;
            detailBox.Font = TextFont;
        });

        titleBox.Bounds = Rectangle.Round(Scaled(40, 157, WindowWidth - 80, 20));
        detailBox.Bounds = Rectangle.Round(Scaled(40, 240, WindowWidth - 80, 96));
        ClientSize = new Size((int) (WindowWidth * Zoom), (int) (WindowHeight * Zoom));
        ShowScrollBar();
        if (corner is not null)
        {
            Location = corner.Value;
        }

        Invalidate();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        SendMessage(titleBox.Handle, CueBannerMessage, (IntPtr) 1, "A few words, like: The printer won't print");

        // over the client's window, but never off the screen
        var under = Owner?.Bounds ?? Screen.FromHandle(Handle).WorkingArea;
        var screen = Screen.FromRectangle(under).WorkingArea;
        var x = under.X + (under.Width - Width) / 2;
        var y = under.Y + (under.Height - Height) / 2;
        Location = new Point(
            Math.Max(screen.Left, Math.Min(x, screen.Right - Width)),
            Math.Max(screen.Top, Math.Min(y, screen.Bottom - Height)));
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        titleBox.Focus();
        if (pictures.Count > 0)
        {
            TakePictures(pictures);
        }
    }

    protected override bool ProcessCmdKey(ref Message message, Keys keys)
    {
        if (keys == Keys.Escape && !isSending)
        {
            Close();
            return true;
        }
        if (keys == Keys.Enter && ActiveControl == titleBox)
        {
            Send();
            return true;
        }

        return base.ProcessCmdKey(ref message, keys);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        animation.Dispose();
        if (captures > 0 && Owner is { IsDisposed: false })
        {
            SetWindowDisplayAffinity(Owner.Handle, ShownInCaptures);
        }

        pictures.ForEach(picture => picture.Dispose());
        base.OnFormClosed(e);
    }

    private void AddBox(TextBox box)
    {
        box.BackColor = Theme.Card;
        box.ForeColor = Theme.Text;
        box.Enter += (_, _) => Invalidate();
        box.Leave += (_, _) => Invalidate();
        Controls.Add(box);
    }

    // Windows would show the bar even when everything fits
    private void ShowScrollBar()
    {
        if (!detailBox.IsHandleCreated)
        {
            return;
        }

        var lines = detailBox.GetLineFromCharIndex(detailBox.TextLength) + 1;
        var isTooLong = lines * detailBox.Font.Height > detailBox.ClientSize.Height;
        var bars = isTooLong ? ScrollBars.Vertical : ScrollBars.None;
        if (detailBox.ScrollBars != bars)
        {
            detailBox.ScrollBars = bars;
        }
    }

    private void HideProblem()
    {
        if (problem is not null)
        {
            problem = null;
            Invalidate();
        }
    }

    private void Animate()
    {
        var isFading = pictures.Any(picture => picture.Thumbnail is not null && DateTime.UtcNow - picture.CameIn < FadeTime);
        if (!IsWaiting && !isFading)
        {
            animation.Stop();
        }

        Invalidate(Rectangle.Round(picturesArea));
    }

    // our own windows stay out of the pictures, each one shows up as soon as it's taken
    private async void TakePictures(List<HelpPicture> wanted)
    {
        animation.Start();
        if (!LeaveOutOfCaptures())
        {
            TakeWhileHidden(wanted);
            return;
        }

        DwmFlush();
        captures++;
        try
        {
            foreach (var picture in wanted)
            {
                var taken = await Task.Run(() => PictureFile.Of(picture.Screen));
                Receive(picture, taken);
            }
        }
        finally
        {
            captures--;
            if (captures == 0 && !IsDisposed)
            {
                SetInCaptures(ShownInCaptures);
            }
        }
    }

    private bool LeaveOutOfCaptures()
    {
        if (SetInCaptures(LeftOutOfCaptures))
        {
            return true;
        }

        SetInCaptures(ShownInCaptures);
        return false;
    }

    private bool SetInCaptures(uint affinity)
    {
        var isSet = SetWindowDisplayAffinity(Handle, affinity);
        if (Owner is not null)
        {
            isSet &= SetWindowDisplayAffinity(Owner.Handle, affinity);
        }

        return isSet;
    }

    // before Windows 10 2004 a window can't be left out, so ours go away for a moment
    private void TakeWhileHidden(List<HelpPicture> wanted)
    {
        var windows = new[] { this, Owner }.Where(window => window is not null).ToList();
        try
        {
            foreach (var window in windows)
            {
                window.Opacity = 0;
                window.Update();
            }

            Thread.Sleep(120);
            foreach (var picture in wanted)
            {
                Receive(picture, PictureFile.Of(picture.Screen));
            }
        }
        finally
        {
            windows.ForEach(window => window.Opacity = 1);
        }
    }

    private void Receive(HelpPicture picture, PictureFile? taken)
    {
        if (IsDisposed)
        {
            taken?.Thumbnail.Dispose();
            return;
        }

        if (taken is null)
        {
            picture.LeaveOut();
        }
        else
        {
            picture.Fill(taken);
        }

        animation.Start();
        Invalidate();
        if (sendWhenTaken && !IsWaiting)
        {
            sendWhenTaken = false;
            Send();
        }
    }

    private void OpenAddMenu(HelpPicture picture, RectangleF area)
    {
        var menu = new ContextMenuStrip { Renderer = new MenuLook(Theme), ShowImageMargin = false };
        menu.Items.Add($"The picture of {picture.PlaceInSentence} again", null, (_, _) =>
        {
            picture.Renew();
            Invalidate();
            TakePictures(new List<HelpPicture> { picture });
        });
        menu.Items.Add("A picture from this computer…", null, (_, _) => ChooseFile(picture));

        // it's still busy with the click while it closes
        menu.Closed += (_, _) => BeginInvoke((Action) menu.Dispose);
        menu.Show(this, Point.Round(new PointF(area.X + area.Width / 2, area.Y + area.Height / 2)));
    }

    private async void ChooseFile(HelpPicture picture)
    {
        using var dialog = new OpenFileDialog
        {
            Title = "Add a picture",
            Filter = "Pictures (*.png, *.jpg, *.bmp, *.gif)|*.png;*.jpg;*.jpeg;*.bmp;*.gif",
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        var path = dialog.FileName;
        picture.Renew(Path.GetFileName(path));
        animation.Start();
        Invalidate();

        var opened = await Task.Run(() => PictureFile.Open(path));
        if (opened is null)
        {
            problem = "That file isn't a picture Windows can open.";
        }

        Receive(picture, opened);
    }

    private async void Send()
    {
        if (isSending)
        {
            return;
        }

        var title = titleBox.Text.Trim();
        if (title.Length == 0)
        {
            problem = "Add a title so IT knows what it's about.";
            titleBox.Focus();
            Invalidate();
            return;
        }

        if (withPictures && IsWaiting)
        {
            sendWhenTaken = true;
            Invalidate();
            return;
        }

        SetSending(true);
        var ask = new PipeAsk { Do = "help", Help = Request(title) };
        var answer = await Task.Run(() => Pipe.Ask(ask, TimeSpan.FromSeconds(100)));
        if (IsDisposed)
        {
            return;
        }

        SetSending(false);
        if (answer.Ok)
        {
            toast("Sent to your IT team", "They'll get back to you.");
            Close();
            return;
        }

        problem = answer.Error ?? "It couldn't be sent. Try again.";
    }

    private void SetSending(bool sending)
    {
        isSending = sending;
        titleBox.Enabled = !sending;
        detailBox.Enabled = !sending;
        Invalidate();
    }

    private HelpRequest Request(string title)
    {
        var request = new HelpRequest
        {
            Title = title,
            Detail = detailBox.Text.Trim(),
            User = ComputerFacts.User,
        };
        request.Facts.AddRange(facts.Select(fact => new HelpFactData { Label = fact.Label, Value = fact.Value }));

        if (withPictures)
        {
            var taken = pictures.Where(picture => picture.Thumbnail is not null);
            request.Pictures.AddRange(taken.Select(picture => new HelpPictureData
            {
                Name = picture.Name,
                Data = Convert.ToBase64String(picture.Jpeg),
            }));
        }

        return request;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr first, string text);

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    private static extern int SetWindowTheme(IntPtr window, string app, string? idList);

    [DllImport("user32.dll")]
    private static extern bool SetWindowDisplayAffinity(IntPtr window, uint affinity);

    [DllImport("dwmapi.dll")]
    private static extern int DwmFlush();
}
