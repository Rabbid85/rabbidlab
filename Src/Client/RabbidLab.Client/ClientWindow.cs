using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Microsoft.Win32;

namespace RabbidLab.Client;

/// <summary>the client's window. State and buttons at the left, this computer and its client at the right</summary>
internal sealed partial class ClientWindow : DrawnWindow
{
    private const float WindowWidth = 880;
    private const float WindowHeight = 600;
    private const float SideWidth = 300;

    // the ring's line only moves two pixels a second
    private const int SlowTick = 250;
    private const int FastTick = 50;

    private readonly Action<string, string> toast;
    private readonly Timer timer = new() { Interval = FastTick };
    private readonly ToolTip hint = new() { InitialDelay = 400 };
    private readonly ComputerFacts facts = new();

    private Status status = new();
    private Font brandFont = null!;
    private Font nameFont = null!;
    private Font countdownFont = null!;
    private Point? reopenAt;

    public ClientWindow(Action<string, string> toast) : base(Theme.Current(null))
    {
        this.toast = toast;
        StartPosition = FormStartPosition.CenterScreen;
        Text = "Rabbid Lab";
        ShowInTaskbar = true;
        ScaleTo(ScreenDpi.AtStart);

        timer.Tick += (_, _) => Animate();
        SystemEvents.UserPreferenceChanged += WindowsLookChanged;
    }

    /// <summary>"x y", so it can open there again after an update</summary>
    public string Place
    {
        get
        {
            var corner = WindowState == FormWindowState.Normal ? Location : RestoreBounds.Location;
            return $"{corner.X} {corner.Y}";
        }
    }

    /// <summary>before it first shows, and only if you could still reach its top there</summary>
    public void OpenAt(string place)
    {
        var parts = place.Split(' ');
        if (parts.Length < 2 || !int.TryParse(parts[0], out var x) || !int.TryParse(parts[1], out var y))
        {
            return;
        }

        if (Screen.AllScreens.Any(screen => screen.WorkingArea.Contains(x + Width / 2, y + 12)))
        {
            StartPosition = FormStartPosition.Manual;
            Location = new Point(x, y);
            reopenAt = Location;
        }
    }

    /// <summary>the status as the service last wrote it</summary>
    public void ShowStatus(Status now)
    {
        var hasCheckedIn = now.State == Status.Connected && status.CheckedIn is not null && now.CheckedIn != status.CheckedIn;
        if (hasCheckedIn)
        {
            ringFinishedAt = DateTime.UtcNow;
            timer.Interval = FastTick;
        }

        status = now;
        Theme = Theme.Current(status.Lab?.Accent);
        BackColor = Theme.Background;
        Text = StatusText.LabName(status);
        isLocked = !Removal.Allowed;
        RunTimer();
        ShowFacts();
    }

    protected override void ScaleTo(int dpi, Point? corner = null)
    {
        var before = Bounds;
        var place = corner is null ? before : new Rectangle(corner.Value, before.Size);
        var screen = Screen.FromRectangle(place).WorkingArea;
        Zoom = ZoomFor(dpi, screen, WindowWidth, WindowHeight);
        var size = new Size((int) Math.Round(WindowWidth * Zoom), (int) Math.Round(WindowHeight * Zoom));

        if (!IsHandleCreated)
        {
            ClientSize = size;
        }
        else if (corner is not null)
        {
            Bounds = new Rectangle(corner.Value, size);
        }
        else
        {
            Bounds = new Rectangle(CenterOn(before, size, screen), size);
        }

        RenewFonts(() =>
        {
            brandFont = NewFont("Segoe UI Semibold", 15);
            nameFont = NewFont("Segoe UI Semibold", 18);
            countdownFont = NewFont("Segoe UI Semibold", 52);
        });
        Invalidate();
    }

    protected override void DrawContent()
    {
        DrawSide();
        DrawMain();
    }

    protected override void HoverChanged(Point mouse)
    {
        if (Hovered == CopyAll)
        {
            hint.Show("Copy for IT", this, mouse.X + (int) (12 * Zoom), mouse.Y + (int) (18 * Zoom), 1600);
        }
        else
        {
            hint.Hide(this);
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        if (reopenAt is not null)
        {
            Location = reopenAt.Value;
            reopenAt = null;
        }
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        RunTimer();
        if (Visible)
        {
            _ = facts.Read(status, ShowFacts);
            ShowFacts();
        }
    }

    protected override bool ProcessCmdKey(ref Message message, Keys keys)
    {
        if (keys == Keys.Escape)
        {
            Hide();
            return true;
        }

        return base.ProcessCmdKey(ref message, keys);
    }

    // closing only hides it, the tray icon stays
    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Hide();
        }

        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            SystemEvents.UserPreferenceChanged -= WindowsLookChanged;
            timer.Dispose();
            hint.Dispose();
        }

        base.Dispose(disposing);
    }

    private static Point CenterOn(Rectangle window, Size size, Rectangle screen)
    {
        var x = window.X + (window.Width - size.Width) / 2;
        var y = window.Y + (window.Height - size.Height) / 2;
        return new Point(
            Math.Max(screen.Left, Math.Min(x, screen.Right - size.Width)),
            Math.Max(screen.Top, Math.Min(y, screen.Bottom - size.Height)));
    }

    private void ShowFacts()
    {
        computerFacts = facts.OfComputer(status);
        clientFacts = ComputerFacts.OfClient(status);
        Invalidate();
    }

    private void RunTimer() => timer.Enabled = Visible && status.State is Status.Connected or Status.Unreachable or Status.Waiting;

    private void Animate()
    {
        Invalidate(Rectangle.Inflate(Rectangle.Round(ringArea), 4, 4));
        if (!busyButton.IsEmpty)
        {
            Invalidate(Rectangle.Inflate(Rectangle.Round(busyButton), 2, 2));
        }

        var isMoving = status.State == Status.Waiting || isCheckingIn || ringFinishedAt is not null || !busyButton.IsEmpty;
        timer.Interval = isMoving ? FastTick : SlowTick;
    }

    private void WindowsLookChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (!IsHandleCreated || e.Category is not (UserPreferenceCategory.General or UserPreferenceCategory.Color))
        {
            return;
        }

        BeginInvoke((Action) (() =>
        {
            Theme = Theme.Current(status.Lab?.Accent);
            Invalidate();
        }));
    }
}
