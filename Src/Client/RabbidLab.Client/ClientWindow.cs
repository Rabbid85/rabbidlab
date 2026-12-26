using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace RabbidLab.Client;

/// <summary>Client window, one page. Left: lab name, countdown ring, Check in now, Ask IT for help, Uninstall. Right: This computer and Client cards. Never shows the server's version, an admin's name or a script's.</summary>
internal sealed class ClientWindow : Form
{
    private const float W = 880, H = 600, Aside = 300;
    private const float Dial = 236, From = 64, Foot = 552; // the ring's size, and the lines it sits between
    private readonly Action<string, string> toast;
    private readonly System.Windows.Forms.Timer tick = new() { Interval = 50 };
    private readonly ToolTip tip = new() { InitialDelay = 400 };
    private readonly List<(RectangleF R, string Id, Action? Click, string? Tip)> hits = new();
    private Status s = new();
    private Ink ink = Ink.Now(null);
    private float k = 1f;
    private string? hover, press, tipFor;
    private bool asking;
    private DateTime? tickAt; // a check-in Check in now asked for just came: the button says so for a moment
    private RectangleF busy; // the button while it works or ticks, drawn again on the tick
    private AskWindow? asked; // Ask IT for help, while it's open
    private DateTime? doneAt; // the ring's finish when a check-in just came
    private RectangleF ring;
    private Font? fBrand, fSub, fBtn, fSmall, fName, fMeta, fH3, fRow, fRing;
    private string? ip;
    private (string? Maker, string? Model, string? Serial)? read; // read from Windows when the inventory hasn't said yet
    private string? domain; // the domain it is joined to, read from Windows once; empty while that's being read
    private (string Text, float K, float W, float H) fitted = ("", 0, 0, 0); // the line under the ring, measured (Fitted)
    private string? copied; // the row whose value was just copied
    private Point? corner; // where to open, once it has its size for that screen (Restore)

    public ClientWindow(Action<string, string> toast)
    {
        this.toast = toast;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.CenterScreen;
        Text = "Rabbid Lab";
        ShowInTaskbar = true;
        KeyPreview = true;
        Scale(Look.StartDpi);
        tick.Tick += (_, _) =>
        {
            Invalidate(Rectangle.Inflate(Rectangle.Round(ring), 4, 4));
            if (!busy.IsEmpty)
            {
                Invalidate(Rectangle.Inflate(Rectangle.Round(busy), 2, 2));
            }
            // The arc moves about two pixels a second. Only what pulses or fades needs 20 frames.
            tick.Interval = s.State == Status.Waiting || asking || doneAt is not null || !busy.IsEmpty ? 50 : 250;
        };
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += Themed;
    }

    /// <summary>Where the window is, for the icon to open it there again after an update (Tray.Keep).</summary>
    public string Place
    {
        get
        {
            var at = WindowState == FormWindowState.Normal ? Location : RestoreBounds.Location;
            return $"{at.X} {at.Y}";
        }
    }

    /// <summary>Before it first shows: at the place a window had, when its top is still on a screen to drag it by.</summary>
    public void Restore(string place)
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
            corner = Location;
        }
    }

    // --- Size and look ---

    // Scale for the screen it is on, never bigger than the screen. A new scale keeps the window centred, or uses Windows' position when it was dragged.
    private void Scale(int dpi, Point? at = null)
    {
        var was = Bounds;
        var area = Screen.FromRectangle(at is { } p ? new Rectangle(p, was.Size) : was).WorkingArea;
        k = Math.Min(dpi <= 0 ? 1f : dpi / 96f, Math.Min(area.Width * 0.94f / W, area.Height * 0.94f / H));
        var size = new Size((int) Math.Round(W * k), (int) Math.Round(H * k));
        if (!IsHandleCreated)
        {
            ClientSize = size;
        }
        else if (at is { } corner)
        {
            Bounds = new Rectangle(corner, size);
        }
        else
        {
            var x = Math.Max(area.Left, Math.Min(was.X + (was.Width - size.Width) / 2, area.Right - size.Width));
            var y = Math.Max(area.Top, Math.Min(was.Y + (was.Height - size.Height) / 2, area.Bottom - size.Height));
            Bounds = new Rectangle(x, y, size.Width, size.Height);
        }
        Font F(string face, float px) => new(face, px * k, FontStyle.Regular, GraphicsUnit.Pixel);
        const string semi = "Segoe UI Semibold", plain = "Segoe UI";
        foreach (var f in new[] { fBrand, fSub, fBtn, fSmall, fName, fMeta, fH3, fRow, fRing })
        {
            f?.Dispose();
        }
        (fBrand, fSub, fBtn, fSmall) = (F(semi, 15), F(plain, 13), F(semi, 13), F(plain, 12));
        (fName, fMeta, fH3, fRow, fRing) = (F(semi, 18), F(plain, 12.5f), F(semi, 13), F(plain, 13), F(semi, 52));
        Invalidate();
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == Look.DpiChanged)
        {
            var (dpi, at) = Look.Moved(m);
            Scale(dpi, at);
            m.Result = IntPtr.Zero;
            return;
        }
        base.WndProc(ref m);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Look.Rounded(Handle);
        // Made at the main screen's scale; opened on another one (where the mouse was), it's drawn at that one's.
        if (Look.Dpi(Handle) is var dpi and > 0 && dpi != Look.StartDpi)
        {
            Scale(dpi);
        }
        // Opened where it was before an update: its corner there, now that it has that screen's size.
        if (corner is { } at)
        {
            Location = at;
            corner = null;
        }
    }

    private void Themed(object? sender, Microsoft.Win32.UserPreferenceChangedEventArgs e)
    {
        if (e.Category is Microsoft.Win32.UserPreferenceCategory.General or Microsoft.Win32.UserPreferenceCategory.Color)
        {
            BeginInvoke((Action) (() => { ink = Ink.Now(s.Lab?.Accent); Invalidate(); }));
        }
    }

    // --- What it shows ---

    /// <summary>The status as the service last wrote it.</summary>
    public void Draw(Status now)
    {
        if (now.CheckedIn != s.CheckedIn && s.CheckedIn is not null && now.State == Status.Connected)
        {
            doneAt = DateTime.UtcNow;
            tick.Interval = 50;
        }
        s = now;
        ink = Ink.Now(s.Lab?.Accent);
        BackColor = ink.Bg;
        Text = Lab;
        tick.Enabled = Visible && s.State is Status.Connected or Status.Unreachable or Status.Waiting;
        Invalidate();
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        tick.Enabled = Visible && s.State is Status.Connected or Status.Unreachable or Status.Waiting;
        if (Visible)
        {
            ip = null;
            Hardware();
            Joined();
        }
    }

    private string Lab => s.Lab?.Name is { Length: > 0 } n ? n : "Rabbid Lab";

    private static string Tone(string state) => state switch
    {
        Status.Connected => "ok",
        Status.Waiting or Status.Starting or Status.Refused => "warn",
        Status.Unreachable or Status.IdentityUnreadable or Status.Rejected => "bad",
        _ => "off",
    };

    private string Title => Words(s);

    /// <summary>The state in a word or two, for the window, the tray icon's menu and its hint: never the server's name.</summary>
    public static string Words(Status s) => s.Blocked ? "Network blocked" : s.State switch
    {
        Status.Connected => "Connected",
        Status.Waiting => "Waiting for approval",
        Status.Unreachable => "Cannot reach the server",
        Status.NoServer => "Not connected",
        Status.Refused => "The server is busy",
        Status.Removed => "Removed",
        Status.Rejected => "Rejected",
        Status.IdentityUnreadable => "Cannot read its credentials",
        _ => "Starting",
    };

    /// <summary>Why the server can't be reached, from Status.Problem, in the window's own words: the service's text can name the server, and no window shows that.</summary>
    private string Why()
    {
        var p = s.Problem ?? "";
        bool Has(string words) => p.IndexOf(words, StringComparison.OrdinalIgnoreCase) >= 0;
        return Has("does not match the fingerprint") ? "The server's certificate does not match the one stored on this computer. An administrator needs to connect this computer again."
            : Has("trust the server's certificate") ? "Windows does not trust the server's certificate."
            : Has("could not be resolved") ? "The server's name was not found (DNS). Check this computer's network connection."
            : Has("timed out") ? "The connection to the server timed out."
            : Has("(HTTP ") ? p
            : Has("http://") ? "This computer is set to an http:// server address. The client connects only over https://."
            : Has("actively refused") || Has("Unable to connect") ? "The server is not accepting connections. It may be stopped or restarting."
            : "No answer from the server.";
    }

    // The line under the ring. The last check-in is on the Client card.
    private string Lead()
    {
        string At(DateTime? utc) => utc is { } t ? t.ToLocalTime().ToString("h:mm tt", CultureInfo.CurrentCulture) : "";
        // Its network is blocked: that, whatever else is so, and the ways back are the buttons.
        if (s.Blocked)
        {
            return s.AdminUnblock ? BlockedWindow.Gone : BlockedWindow.Says;
        }
        return s.State switch
        {
            Status.Connected => $"Checked in at {At(s.CheckedIn)}",
            Status.Waiting => "An admin needs to approve this computer.",
            Status.Unreachable => Why(),
            Status.NoServer => "Connect to a server here. Or uninstall this client and install the one from the server's console, which already knows its server.",
            Status.Refused => "It tries again in a few minutes.",
            Status.Removed => "It was taken out of Devices. It reconnects by itself.",
            Status.Rejected => $"{Lab} did not let this computer in. An admin can allow it again in Devices. It asks once a day.",
            Status.IdentityUnreadable => "Reinstall the client, or contact your IT team.",
            _ => "Waiting for the Rabbid Lab Client service to start.",
        };
    }

    // --- Drawing ---

    private RectangleF R(float x, float y, float w, float h) => new(x * k, y * k, w * k, h * k);

    private void Say(Graphics g, string text, Font? f, Color c, RectangleF r, TextFormatFlags flags = TextFormatFlags.Left | TextFormatFlags.Top) =>
        TextRenderer.DrawText(g, text, f, Rectangle.Round(r), c, flags | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);

    private float Measure(Graphics g, string text, Font? f, float width, bool wrap) =>
        TextRenderer.MeasureText(g, text, f, new Size((int) (width * k), int.MaxValue), (wrap ? TextFormatFlags.WordBreak : TextFormatFlags.SingleLine) | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Height / k;

    private float TextWidth(Graphics g, string text, Font? f) =>
        TextRenderer.MeasureText(g, text, f, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width / k;

    private void Hit(RectangleF r, string id, Action? click, string? tipText = null) => hits.Add((r, id, click, tipText));

    private void Button(Graphics g, RectangleF r, string label, string id, Action click, bool primary, string? glyph = null)
    {
        var on = hover == id;
        var down = press == id;
        using (var p = Ink.Round(r, 8 * k))
        {
            var back = primary ? (down ? Ink.Mix(ink.Accent, Color.Black, 0.12f) : on ? Ink.Mix(ink.Accent, Color.White, 0.14f) : ink.Accent) : on ? ink.Hover : ink.Btn;
            using var b = new SolidBrush(back);
            g.FillPath(b, p);
            if (!primary)
            {
                using var line = new Pen(ink.BtnLine, k);
                g.DrawPath(line, p);
            }
        }
        var fore = primary ? Color.White : ink.Head;
        if (glyph == "dots")
        {
            // Busy: the label, then three dots pulsing in turn.
            var tw = TextWidth(g, label, fBtn) * k;
            var w = tw + 6 * k + 20 * k;
            var x = r.X + (r.Width - w) / 2;
            Say(g, label, fBtn, fore, new RectangleF(x, r.Y, tw + 4 * k, r.Height), TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
            var ms = DateTime.UtcNow.TimeOfDay.TotalMilliseconds;
            for (var i = 0; i < 3; i++)
            {
                var t = ((ms - i * 200) % 1400 + 1400) % 1400 / 1400;
                var o = t < 0.4 ? 0.22 + 0.78 * (t / 0.4) : t < 0.8 ? 1 - 0.78 * ((t - 0.4) / 0.4) : 0.22;
                using var dot = new SolidBrush(Color.FromArgb((int) (o * 255), fore));
                g.FillEllipse(dot, x + tw + 6 * k + i * 8 * k, r.Y + r.Height / 2 + 1 * k, 4 * k, 4 * k);
            }
        }
        else if (glyph is null)
        {
            Say(g, label, fBtn, fore, r, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
        }
        else
        {
            var w = TextWidth(g, label, fBtn) * k + 23 * k;
            var x = r.X + (r.Width - w) / 2;
            Glyphs.Draw(g, glyph, new RectangleF(x, r.Y + (r.Height - 15 * k) / 2, 15 * k, 15 * k), fore, 1.8f);
            Say(g, label, fBtn, fore, new RectangleF(x + 23 * k, r.Y, r.Width, r.Height), TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
        }
        Hit(r, id, click);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Ink.Smooth(g);
        hits.Clear();
        busy = RectangleF.Empty;
        g.Clear(ink.Bg);
        using (var aside = new SolidBrush(ink.Aside))
        {
            g.FillRectangle(aside, R(0, 0, Aside, H));
        }
        using (var line = new Pen(ink.Line, Math.Max(1, k)))
        {
            g.DrawLine(line, Aside * k, 0, Aside * k, H * k);
        }
        PaintAside(g);
        PaintMain(g);
        using var edge = new Pen(ink.Edge, Math.Max(1, k));
        g.DrawRectangle(edge, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
    }

    private void PaintAside(Graphics g)
    {
        // The lab: its mark and its name (two lines at most).
        Glyphs.Mark(g, R(24, 29, 28, 28), ink.AccentSoft);
        var nameH = Math.Min(Measure(g, Lab, fBrand, 214, wrap: true), 40);
        Say(g, Lab, fBrand, ink.Head, R(62, 43 - nameH / 2, 214, nameH + 2), TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis);

        // At the foot, Uninstall; the version is on the Client card.
        var un = R(17, Foot, 90, 30);
        var unInk = hover == "uninstall" ? ink.Head : ink.Soft;
        if (hover == "uninstall")
        {
            using var p = Ink.Round(un, 6 * k);
            using var b = new SolidBrush(ink.Btn);
            g.FillPath(b, p);
        }
        Glyphs.Draw(g, Removal.Allowed ? "trash" : "lock", R(24, Foot + 8.5f, 13, 13), unInk, 2f);
        Say(g, "Uninstall", fMeta, unInk, R(44, Foot, 80, 30), TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
        Hit(un, "uninstall", Uninstall);

        // The ring keeps its place in every state: what is under it grows downwards, and the ring moves up only when that would not fit.
        var says = Lead();
        var (leadW, leadH) = Fitted(g, says);
        var buttons = Buttons();
        // The lab's own line under the buttons (Settings > Help requests).
        var reach = s.Help is { On: true, Text: { Length: > 0 } said } && s.State is not (Status.NoServer or Status.Removed) ? said : null;
        var reachH = reach is null ? 0 : Math.Min(Measure(g, reach, fSmall, 252, wrap: true), 72) + 12;
        var under = 18 + Math.Max(36, leadH) + 14 + Math.Max(0, buttons.Count * 46 - 8);
        var home = From + (Foot - From - (Dial + 18 + 36 + 14 + 84 + reachH)) / 2;
        var top = Math.Max(From, Math.Min(home, Foot - 4 - Dial - under - reachH));
        ring = R((Aside - Dial) / 2, top, Dial, Dial);
        PaintRing(g, ring);
        var y = top + Dial + 18;
        Say(g, says, fSub, ink.Soft, R((Aside - leadW) / 2, y, leadW, leadH + 2), TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak);
        y += Math.Max(36, leadH) + 14;
        foreach (var (label, id, click, primary) in buttons)
        {
            var at = R(24, y, 252, 38);
            if (asking && id is "checkin" or "retry")
            {
                busy = at;
                Button(g, at, id == "retry" ? "Trying" : "Checking in", id, click, primary, "dots");
            }
            else if (id == "checkin" && tickAt is { } t && DateTime.UtcNow - t < TimeSpan.FromMilliseconds(1600))
            {
                // Checked in: a tick for a moment, then Check in now again.
                busy = at;
                Button(g, at, "Checked in", id, click, primary, "check");
            }
            else
            {
                Button(g, at, label, id, click, primary, id == "ask" ? "message" : null);
            }
            y += 46;
        }
        if (reach is not null && Foot - 4 - (y + 4) is var room and >= 16)
        {
            Say(g, reach, fSmall, ink.Muted, R(24, y + 4, 252, Math.Min(reachH - 12, room) + 2), TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis);
        }
    }

    // The narrowest box that keeps the text's number of lines, so no line ends on a single word. Measured again only when the words or the scale change.
    private (float W, float H) Fitted(Graphics g, string text)
    {
        if (fitted.Text != text || fitted.K != k)
        {
            var h = Measure(g, text, fSub, 252, wrap: true);
            var w = 252f;
            while (w > 120 && Measure(g, text, fSub, w - 6, wrap: true) <= h)
            {
                w -= 6;
            }
            fitted = (text, k, w, h);
        }
        return (fitted.W, fitted.H);
    }

    private List<(string Label, string Id, Action Click, bool Primary)> Buttons()
    {
        var list = new List<(string, string, Action, bool)>();
        if (s.Blocked)
        {
            list.Add(("Unblock with a code", "code", () => new UnblockWindow(Lab).Show(), true));
            if (s.AdminUnblock)
            {
                list.Add(("Unblock as an administrator", "admin", BlockedWindow.AsAdministrator, false));
            }
            if (s.State == Status.Connected && s.Help is { On: true })
            {
                list.Add(("Ask IT for help", "ask", Ask, false));
            }
            return list;
        }
        switch (s.State)
        {
            case Status.Connected or Status.Waiting:
                list.Add(("Check in now", "checkin", CheckIn, true));
                // A request can be sent only once the computer is let in, and where the lab has it on.
                if (s.State == Status.Connected && s.Help is { On: true })
                {
                    list.Add(("Ask IT for help", "ask", Ask, false));
                }
                break;
            case Status.Unreachable or Status.Refused:
                list.Add(("Try again now", "retry", CheckIn, true));
                list.Add(("Connect to another server", "connect", Connect, false));
                break;
            case Status.NoServer or Status.Removed:
                list.Add(("Connect to a server", "connect", Connect, true));
                break;
            case Status.Rejected:
                list.Add(("Ask again now", "retry", CheckIn, true));
                list.Add(("Connect to another server", "connect", Connect, false));
                break;
        }
        return list;
    }

    // The state, and the time to the next check-in, inside the ring.
    private void PaintRing(Graphics g, RectangleF box)
    {
        const TextFormatFlags centred = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine;
        var c = RectangleF.Inflate(box, -4 * k, -4 * k);
        var (cx, cy) = (box.X + box.Width / 2, box.Y + box.Height / 2);
        var now = DateTime.UtcNow;
        void Name(float y) => Say(g, Title, fBrand, ink.Head, new RectangleF(box.X + 14 * k, cy + y * k, box.Width - 28 * k, 22 * k), centred);
        void Sign(string glyph, Color colour)
        {
            Name(-42);
            Glyphs.Draw(g, glyph, new RectangleF(cx - 23 * k, cy - 8 * k, 46 * k, 46 * k), colour, 1.5f);
        }
        if (s.Blocked)
        {
            // Network blocked: the ring whole and red, a lock in it, as the window that came up when it was blocked.
            using (var fill = new SolidBrush(Color.FromArgb(18, ink.Bad)))
            using (var line = new Pen(Color.FromArgb(190, ink.Bad), 3 * k))
            {
                g.FillEllipse(fill, c);
                g.DrawEllipse(line, c);
            }
            Sign("lock", ink.Bad);
            return;
        }
        var counting = s.State is Status.Connected or Status.Unreachable;
        using (var track = new Pen(ink.Ring, 3 * k))
        {
            if (!counting && s.State != Status.Waiting)
            {
                track.DashStyle = DashStyle.Dot;
                track.Width = 2.5f * k;
            }
            g.DrawEllipse(track, c);
        }
        if (counting)
        {
            // What's left to the next check-in as 4:59 (5 minutes connected, a minute offline), the arc filling over it.
            var every = Status.Every(s.State).TotalSeconds;
            var next = s.Next ?? (s.CheckedIn ?? now).AddSeconds(every);
            var left = Math.Max(0, Math.Min(every, (next - now).TotalSeconds));
            var secs = (int) Math.Ceiling(left);
            var (alpha, shown) = (255, 1f);
            var sweep = (float) ((every - left) / every * 360);
            // A check-in just came: the arc finishes its sweep and fades, then starts again; the new number fades in.
            if (doneAt is { } d && (now - d).TotalMilliseconds is var ms and < 700)
            {
                sweep = 360;
                alpha = ms < 350 ? 255 : (int) (255 * (1 - (ms - 350) / 350));
                shown = (float) Math.Min(1, ms / 450);
            }
            else
            {
                doneAt = null;
            }
            if (sweep > 0.5f && alpha > 0)
            {
                using var arc = new Pen(Color.FromArgb(alpha, s.State == Status.Connected ? ink.Head : ink.Bad), 3 * k) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                g.DrawArc(arc, c, -90, sweep);
            }
            Name(-51);
            Say(g, $"{secs / 60}:{secs % 60:00}", fRing, Ink.Mix(ink.Aside, ink.Head, shown), new RectangleF(box.X, cy - 31 * k, box.Width, 64 * k), centred);
            Say(g, s.State == Status.Connected ? "until the next check-in" : "until the next try", fMeta, ink.Muted, new RectangleF(box.X, cy + 32 * k, box.Width, 18 * k), centred);
        }
        else if (s.State == Status.Waiting)
        {
            // Waiting for approval: a dot circles the ring slowly and three dots pulse in the middle.
            var ms = now.TimeOfDay.TotalMilliseconds;
            var a = (ms % 4000 / 4000 * 2 * Math.PI) - Math.PI / 2;
            using (var sat = new SolidBrush(ink.Head))
            {
                g.FillEllipse(sat, (float) (cx + Math.Cos(a) * c.Width / 2 - 4 * k), (float) (cy + Math.Sin(a) * c.Width / 2 - 4 * k), 8 * k, 8 * k);
            }
            Name(-42);
            for (var i = 0; i < 3; i++)
            {
                // 0.22 to 1 and back over 1.4 s, each a fifth of a second after the one before.
                var t = ((ms - i * 200) % 1400 + 1400) % 1400 / 1400;
                var o = t < 0.4 ? 0.22 + 0.78 * (t / 0.4) : t < 0.8 ? 1 - 0.78 * ((t - 0.4) / 0.4) : 0.22;
                using var dot = new SolidBrush(Color.FromArgb((int) (o * 255), ink.Head));
                g.FillEllipse(dot, cx + (i - 1) * 18 * k - 5 * k, cy + 6 * k, 10 * k, 10 * k);
            }
        }
        else
        {
            Sign(s.State switch { Status.NoServer or Status.Removed => "plug", Status.IdentityUnreadable or Status.Rejected => "x", _ => "clock" }, ink.Tone(Tone(s.State)));
        }
    }

    private void PaintMain(Graphics g)
    {
        // The computer, and the window's own buttons.
        var tile = R(CardLeft, 22, 42, 42);
        using (var p = Ink.Round(tile, 11 * k))
        using (var b = new SolidBrush(ink.Tile))
        using (var line = new Pen(ink.Line, k))
        {
            g.FillPath(b, p);
            g.DrawPath(line, p);
        }
        Glyphs.Draw(g, "monitor", R(CardLeft + 11, 33, 20, 20), ink.Soft, 2f);
        Say(g, Environment.MachineName, fName, ink.Head, R(384, 23, 400, 24), TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
        Say(g, $"{Machine.Os} · {Me}", fMeta, ink.Muted, R(384, 47, 400, 18), TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
        foreach (var (x, id, glyph) in new[] { (W - 75f, "min", "minus"), (W - 39f, "close", "close") })
        {
            var r = R(x, 5, 34, 30);
            if (hover == id)
            {
                using var p = Ink.Round(r, 6 * k);
                using var b = new SolidBrush(id == "close" ? Color.FromArgb(0xC4, 0x2B, 0x1C) : ink.Hover);
                g.FillPath(b, p);
            }
            Glyphs.Draw(g, glyph, new RectangleF(r.X + 10 * k, r.Y + 8 * k, 14 * k, 14 * k), hover == "close" && id == "close" ? Color.White : ink.Soft, 1.4f);
            Hit(r, id, id == "close" ? Hide : () => WindowState = FormWindowState.Minimized);
        }

        PaintCards(g);
    }

    private static string Me => string.IsNullOrEmpty(Environment.UserDomainName) ? Environment.UserName : $"{Environment.UserDomainName}\\{Environment.UserName}";

    // --- The two cards ---

    /// <summary>This computer, as Copy for IT copies it. Its card leaves out what the top of the window already says.</summary>
    public List<(string Label, string Value, string? Note)> Facts()
    {
        var (maker, model, serial) = (s.Maker, s.Model, s.Serial);
        if (model is null && read is { } r)
        {
            (maker, model, serial) = r;
        }
        // Read, and the maker set none (Inventory.Hardware leaves the firmware's fill-in words out): Not available.
        var none = read is null && s.Model is null ? "Not read yet" : "Not available";
        var made = model is null ? (maker is { Length: > 0 } only ? Tidy(only) : none) : maker is { Length: > 0 } m && !model.StartsWith(m, StringComparison.OrdinalIgnoreCase) ? $"{Tidy(m)} {model}" : model;
        return new List<(string, string, string?)>
        {
            ("Computer name", Environment.MachineName, null), ("Signed-in user", Me, null), ("IP address", Ip(), null),
            ("Domain", domain is { Length: > 0 } joined ? joined : "Not read yet", null), ("Make and model", made, null),
            ("Serial number", serial is { Length: > 0 } ? serial : none, null), ("Windows", Machine.Os, null),
        };
    }

    /// <summary>The client's own facts, as its card lists them: its server's address last, and never the server's version.</summary>
    public List<(string Label, string Value, string? Note)> About()
    {
        static string When(DateTime? utc, string none) => utc is not { } u ? none
            : u.ToLocalTime() is var t && t.Date == DateTime.Today ? $"Today, {t:h:mm tt}" : t.ToString("MMM d, yyyy, h:mm tt", CultureInfo.CurrentCulture);
        var current = s.State == Status.Connected && s.ServerVersion == Agent.Version ? "Up to date" : null;
        var list = new List<(string, string, string?)>
        {
            ("Version", Agent.Version, current), ("Client ID", s.Id is { Length: > 0 } id ? id : "None yet", null),
            ("Installed", When(s.Installed, "Not available"), null), ("Last update", When(s.Updated, "Not updated yet"), null),
            ("Service started", When(s.ServiceStarted, "Not running"), null),
            ("Last check-in", s.State == Status.Waiting ? "Waiting for approval" : When(s.CheckedIn, "Never"), null),
        };
        if (s.Server is { Length: > 0 } server)
        {
            list.Add(("Server", server, null));
        }
        return list;
    }

    // "Dell Inc." reads as Dell.
    private static string Tidy(string maker) => maker.Replace(" Inc.", "").Replace(", Inc.", "").Replace(" Corporation", "").Trim();

    private string Ip()
    {
        if (ip is not null)
        {
            return ip;
        }
        try
        {
            ip = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is not NetworkInterfaceType.Loopback and not NetworkInterfaceType.Tunnel)
                .Select(n => n.GetIPProperties())
                .OrderByDescending(p => p.GatewayAddresses.Count > 0)
                .SelectMany(p => p.UnicastAddresses)
                .Select(a => a.Address)
                .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork)?.ToString() ?? "None";
        }
        catch (NetworkInformationException)
        {
            ip = "Unknown";
        }
        return ip;
    }

    // Make, model and serial number from Windows, when the inventory hasn't been sent yet.
    private void Hardware()
    {
        if (s.Model is not null || read is not null)
        {
            return;
        }
        Task.Run(() =>
        {
            read = Inventory.Hardware(); // the inventory's own reader: no fill-in words from the firmware
            try
            {
                BeginInvoke((Action) Invalidate);
            }
            catch (InvalidOperationException)
            {
                // Closed.
            }
        });
    }

    // The domain this computer is joined to, from Windows, once: off the window's thread, then drawn.
    private void Joined()
    {
        if (domain is not null)
        {
            return;
        }
        domain = "";
        Task.Run(() =>
        {
            var joined = Inventory.Domain() ?? "Not joined to a domain";
            try
            {
                BeginInvoke((Action) (() => { domain = joined; Invalidate(); }));
            }
            catch (InvalidOperationException)
            {
                // Closed.
            }
        });
    }

    private const float CardLeft = 328, CardWide = 524, CardHead = 43, CardPad = 4, CardGap = 24, CardsTop = 88, CardsFoot = 579;

    // Two stacked cards under the computer name, filling the window to its foot: the computer, then the client. The computer card skips name, Windows and signed-in user (shown at the top).
    private void PaintCards(Graphics g)
    {
        var computer = Facts().Where(f => f.Label is "IP address" or "Domain" or "Make and model" or "Serial number").ToList();
        var client = About();
        const float around = CardHead + 1 + CardPad * 2;
        var row = (float) Math.Floor((CardsFoot - CardsTop - CardGap - around * 2) / (computer.Count + client.Count));
        Card(g, CardsTop, row, "monitor", "This computer", computer, copy: true);
        Card(g, CardsTop + around + computer.Count * row + CardGap, row, "shield", "Client", client, copy: false);
    }

    // A line one pixel sharp, whatever the scale.
    private void Hair(Graphics g, Brush b, float x, float y, float w) =>
        g.FillRectangle(b, (float) Math.Round(x * k), (float) Math.Round(y * k), (float) Math.Round(w * k), Math.Max(1, (float) Math.Round(k)));

    // A card: its icon and name on top (and Copy for IT, which copies both cards), then a row for each fact. Click a row to copy its value.
    private void Card(Graphics g, float y, float row, string glyph, string name, List<(string Label, string Value, string? Note)> facts, bool copy)
    {
        var box = R(CardLeft, y, CardWide, CardHead + 1 + CardPad * 2 + facts.Count * row);
        using var hair = new SolidBrush(ink.Line);
        using (var p = Ink.Round(box, 10 * k))
        using (var b = new SolidBrush(ink.Tile))
        using (var line = new Pen(ink.Line, Math.Max(1, k)))
        {
            g.FillPath(b, p);
            g.DrawPath(line, p);
        }
        Glyphs.Draw(g, glyph, R(CardLeft + 17, y + 14, 15, 15), ink.Soft, 2f);
        Say(g, name, fH3, ink.Head, R(CardLeft + 42, y, 300, CardHead), TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
        if (copy)
        {
            var at = R(CardLeft + CardWide - 40, y + 6.5f, 30, 30);
            using (var p = Ink.Round(at, 6 * k))
            using (var b = new SolidBrush(hover == "copy" ? ink.Hover : ink.Btn))
            using (var line = new Pen(ink.BtnLine, k))
            {
                g.FillPath(b, p);
                g.DrawPath(line, p);
            }
            Glyphs.Draw(g, "copy", R(CardLeft + CardWide - 32.5f, y + 14, 15, 15), hover == "copy" ? ink.Head : ink.Soft, 2f);
            Hit(at, "copy", CopyForIt, "Copy for IT");
        }
        Hair(g, hair, CardLeft, y + CardHead, CardWide);
        var top = y + CardHead + 1 + CardPad;
        const TextFormatFlags line1 = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine;
        for (var i = 0; i < facts.Count; i++)
        {
            var (label, value, note) = facts[i];
            var id = "fact " + label;
            var at = R(CardLeft + 1, top, CardWide - 2, row);
            if (hover == id)
            {
                using var over = new SolidBrush(ink.Hover);
                g.FillRectangle(over, at);
            }
            Say(g, label, fRow, ink.Muted, R(CardLeft + 17, top, 176, row), line1);
            Say(g, value, fRow, ink.Text, R(CardLeft + 197, top, 268, row), line1 | TextFormatFlags.EndEllipsis);
            if (note is not null)
            {
                Say(g, note, fSmall, ink.Ok, R(CardLeft + 207 + TextWidth(g, value, fRow), top, 120, row), line1);
            }
            if (copied == id)
            {
                Say(g, "Copied", fSmall, ink.Ok, R(CardLeft + CardWide - 77, top, 60, row), line1 | TextFormatFlags.Right);
            }
            else if (hover == id)
            {
                Glyphs.Draw(g, "copy", R(CardLeft + CardWide - 30, top + (row - 13) / 2, 13, 13), ink.Soft, 2f);
            }
            if (i < facts.Count - 1)
            {
                Hair(g, hair, CardLeft + 17, top + row, CardWide - 34);
            }
            Hit(at, id, () => CopyFact(id, value));
            top += row;
        }
    }

    // --- Mouse and keys ---

    private (RectangleF R, string Id, Action? Click, string? Tip)? HitAt(Point p) =>
        hits.LastOrDefault(h => h.R.Contains(p)) is var h && h.Id is not null ? h : null;

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var h = HitAt(e.Location);
        Cursor = h is not null ? Cursors.Hand : Cursors.Default;
        if (h?.Id != hover)
        {
            hover = h?.Id;
            Invalidate();
        }
        if (h?.Tip is { } said && tipFor != h.Value.Id)
        {
            tipFor = h.Value.Id;
            tip.Show(said, this, e.X + (int) (12 * k), e.Y + (int) (18 * k), 1600);
        }
        else if (h?.Tip is null && tipFor is not null)
        {
            tipFor = null;
            tip.Hide(this);
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        hover = null;
        tipFor = null;
        tip.Hide(this);
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left)
        {
            return;
        }
        if (HitAt(e.Location) is { } h)
        {
            press = h.Id;
            Invalidate();
            return;
        }
        // Dragged by anywhere that isn't a button: the window has no title bar of its own.
        Look.Drag(Handle);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        var h = HitAt(e.Location);
        var was = press;
        press = null;
        Invalidate();
        if (h is not null && h.Value.Id == was)
        {
            h.Value.Click?.Invoke();
        }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keys)
    {
        if (keys == Keys.Escape)
        {
            Hide();
            return true;
        }
        return base.ProcessCmdKey(ref msg, keys);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        // Closing only hides it; the icon stays.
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
            Microsoft.Win32.SystemEvents.UserPreferenceChanged -= Themed;
            tick.Dispose();
            tip.Dispose();
        }
        base.Dispose(disposing);
    }

    // --- What the buttons do ---

    // Check in now (or Try again now): the service starts its round at once; a notification only when it fails.
    private void CheckIn()
    {
        if (asking)
        {
            return;
        }
        asking = true;
        tick.Interval = 50;
        Invalidate();
        var before = s.CheckedIn;
        var lab = Lab;
        Task.Run(() =>
        {
            var answer = Pipe.Ask(new PipeAsk { Do = "checkin" }, TimeSpan.FromSeconds(5));
            Status? after = null;
            if (answer.Ok)
            {
                for (var i = 0; i < 40; i++)
                {
                    System.Threading.Thread.Sleep(500);
                    after = Status.Read();
                    if (after is not null && (after.CheckedIn != before || (after.State == Status.Unreachable && after.Next is { } n && n > DateTime.UtcNow.AddSeconds(30))))
                    {
                        break;
                    }
                }
            }
            try
            {
                BeginInvoke((Action) (() =>
                {
                    asking = false;
                    if (after is not null)
                    {
                        Draw(after);
                    }
                    if (!answer.Ok)
                    {
                        toast(lab, answer.Error ?? "Could not check in.");
                    }
                    else if (after?.State == Status.Connected && after.CheckedIn != before)
                    {
                        tickAt = DateTime.UtcNow; // no notification: the button ticks and the window says when
                    }
                    else if (after?.State == Status.Unreachable)
                    {
                        toast(lab, "Still cannot reach the server. It tries again every minute.");
                    }
                    Invalidate();
                }));
            }
            catch (InvalidOperationException)
            {
                // Closed.
            }
        });
    }

    // Another server: the address isn't filled in (people need to know it, and it isn't shown here).
    private void Connect() => new ConnectWindow().Show();

    // Uninstalling goes through Windows Installer, which refuses unless the server has allowed it (Removal).
    private void Uninstall()
    {
        if (!Removal.Allowed)
        {
            try
            {
                Process.Start(new ProcessStartInfo(Application.ExecutablePath, "--unlock") { Verb = "runas", UseShellExecute = true })?.Dispose();
            }
            catch (Win32Exception)
            {
                // No administrator said yes: it stays locked.
            }
            return;
        }
        if (MessageBox.Show(this, "Uninstall the Rabbid Lab client from this computer? It leaves Rabbid Lab and stops checking in.", Lab, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
        {
            return;
        }
        if (!Removal.Uninstall(quiet: false))
        {
            MessageBox.Show(this, "Could not start the uninstall. Use Settings > Apps > Installed apps instead.", Lab, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void CopyForIt()
    {
        // Everything as text, each part under its heading: the computer (with what the top shows) and the client with its state.
        static string Lines(string head, IEnumerable<(string Label, string Value, string? Note)> facts) =>
            head + Environment.NewLine + string.Join(Environment.NewLine, facts.Select(f => $"{f.Label}: {f.Value}{(f.Note is null ? "" : $" ({f.Note.ToLowerInvariant()})")}"));
        if (Clip(Lines("This computer", Facts()) + Environment.NewLine + Environment.NewLine + Lines("Client", new[] { ("Status", Title, (string?) null) }.Concat(About()))))
        {
            toast("Copied", "Paste it into your email or ticket to IT.");
        }
    }

    // One value: its row says Copied for a moment.
    private async void CopyFact(string id, string value)
    {
        if (!Clip(value))
        {
            return;
        }
        copied = id;
        Invalidate();
        await Task.Delay(1300);
        if (copied == id && !IsDisposed)
        {
            copied = null;
            Invalidate();
        }
    }

    private bool Clip(string text)
    {
        try
        {
            Clipboard.SetText(text);
            return true;
        }
        catch (ExternalException)
        {
            toast("Couldn't copy", "Another program is using the clipboard. Try again.");
            return false;
        }
    }

    // Ask IT for help: one window at a time (a second click brings it forward). It takes the screen captures itself (AskWindow.Take) so this window doesn't freeze.
    private void Ask()
    {
        if (asked is { IsDisposed: false })
        {
            asked.Activate();
            return;
        }
        var mode = s.Help?.Pictures ?? "all";
        var shots = mode == "never" ? new List<Shot>() : Shot.Screens();
        // Sent with the request: this computer, and the client's version and last check-in.
        var sent = Facts().Concat(About().Where(f => f.Label is "Version" or "Last check-in")).Select(f => (f.Label == "Version" ? "Client version" : f.Label, f.Value)).ToList();
        asked = new AskWindow(ink, mode, shots, sent, toast) { Owner = this };
        asked.FormClosed += (_, _) => asked = null;
        asked.Show(this);
    }
}
