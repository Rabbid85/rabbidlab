using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace RabbidLab.Client;

/// <summary>the left side: the lab, the ring, what you can do, and Uninstall at the foot</summary>
internal sealed partial class ClientWindow
{
    private const float RingSize = 236;
    private const float RingTop = 64;
    private const float FootTop = 552;
    private const float ButtonStep = 46;

    private const TextFormatFlags Centered = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter;

    private static readonly TimeSpan CheckedInShows = TimeSpan.FromMilliseconds(1600);

    private RectangleF ringArea;
    private RectangleF busyButton; // drawn again on every tick
    private DateTime? ringFinishedAt;
    private DateTime? checkedInAt;
    private bool isCheckingIn;
    private bool isLocked;

    private string leadMeasured = "";
    private float leadZoom;
    private SizeF leadSize;

    private void DrawSide()
    {
        busyButton = RectangleF.Empty;
        using (var side = new SolidBrush(Theme.Side))
        {
            Canvas.FillRectangle(side, Scaled(0, 0, SideWidth, WindowHeight));
        }
        using (var line = new Pen(Theme.Line, Math.Max(1, Zoom)))
        {
            Canvas.DrawLine(line, SideWidth * Zoom, 0, SideWidth * Zoom, WindowHeight * Zoom);
        }

        DrawLab();
        DrawUninstall();
        DrawMiddle();
    }

    private void DrawLab()
    {
        LabMark.Draw(Canvas, Scaled(24, 29, 28, 28), Theme.AccentSoft);

        // two lines at most
        var name = StatusText.LabName(status);
        var height = Math.Min(WrappedHeightOf(name, brandFont, 214), 40);
        WriteWrapped(name, brandFont, Theme.Heading, Scaled(62, 43 - height / 2, 214, height + 2), TextFormatFlags.EndEllipsis);
    }

    private void DrawUninstall()
    {
        const string id = "uninstall";
        var area = Scaled(17, FootTop, 90, 30);
        var color = Theme.Soft;
        if (Hovered == id)
        {
            color = Theme.Heading;
            Shapes.Fill(Canvas, area, 6 * Zoom, Theme.Button);
        }

        Icons.Draw(Canvas, isLocked ? "lock" : "trash", Scaled(24, FootTop + 8.5f, 13, 13), color);
        WriteLine("Uninstall", DetailFont, color, Scaled(44, FootTop, 80, 30), TextFormatFlags.VerticalCenter);
        AddSpot(area, id, Uninstall);
    }

    // the ring stays put in every state, it only moves up when what's under it wouldn't fit
    private void DrawMiddle()
    {
        var lead = StatusText.Lead(status);
        var leadBox = LeadSize(lead);
        var leadHeight = Math.Max(36, leadBox.Height);
        var buttons = Buttons();
        var contact = Contact();
        var contactHeight = contact is null ? 0 : Math.Min(WrappedHeightOf(contact, SmallFont, 252), 72) + 12;

        var under = 18 + leadHeight + 14 + Math.Max(0, buttons.Count * ButtonStep - 8);
        var usual = RingTop + (FootTop - RingTop - (RingSize + 18 + 36 + 14 + 84 + contactHeight)) / 2;
        var lowest = FootTop - 4 - RingSize - under - contactHeight;
        var top = Math.Max(RingTop, Math.Min(usual, lowest));

        ringArea = Scaled((SideWidth - RingSize) / 2, top, RingSize, RingSize);
        DrawRing();

        var y = top + RingSize + 18;
        var leadArea = Scaled((SideWidth - leadBox.Width) / 2, y, leadBox.Width, leadBox.Height + 2);
        WriteWrapped(lead, TextFont, Theme.Soft, leadArea, TextFormatFlags.HorizontalCenter);

        y += leadHeight + 14;
        foreach (var button in buttons)
        {
            DrawButton(button, Scaled(24, y, 252, 38));
            y += ButtonStep;
        }

        var room = FootTop - 4 - (y + 4);
        if (contact is not null && room >= 16)
        {
            var area = Scaled(24, y + 4, 252, Math.Min(contactHeight - 12, room) + 2);
            WriteWrapped(contact, SmallFont, Theme.Muted, area, TextFormatFlags.HorizontalCenter | TextFormatFlags.EndEllipsis);
        }
    }

    // the lab's own line, Settings, Help requests
    private string? Contact()
    {
        var isShown = status.Help is { On: true, Text.Length: > 0 } && status.State is not (Status.NoServer or Status.Removed);
        return isShown ? status.Help!.Text : null;
    }

    // as narrow as it gets without another line, so no line has just one word
    private SizeF LeadSize(string lead)
    {
        if (leadMeasured == lead && leadZoom == Zoom)
        {
            return leadSize;
        }

        var width = 252f;
        var height = WrappedHeightOf(lead, TextFont, width);
        while (width > 120 && WrappedHeightOf(lead, TextFont, width - 6) <= height)
        {
            width -= 6;
        }

        leadMeasured = lead;
        leadZoom = Zoom;
        leadSize = new SizeF(width, height);
        return leadSize;
    }

    private List<SideButton> Buttons()
    {
        var buttons = new List<SideButton>();
        var canAsk = status.State == Status.Connected && status.Help is { On: true };
        if (status.Blocked)
        {
            buttons.Add(new SideButton("Unblock with a code", "code", UnblockWithCode, isPrimary: true));
            if (status.AdminUnblock)
            {
                buttons.Add(new SideButton("Unblock as an administrator", "admin", BlockedWindow.AskAdministrator));
            }
        }
        else
        {
            switch (status.State)
            {
                case Status.Connected or Status.Waiting:
                    buttons.Add(new SideButton("Check in now", "checkin", CheckIn, isPrimary: true));
                    break;
                case Status.Unreachable or Status.Refused:
                    buttons.Add(new SideButton("Try again now", "retry", CheckIn, isPrimary: true));
                    buttons.Add(new SideButton("Connect to another server", "connect", Connect));
                    break;
                case Status.NoServer or Status.Removed:
                    buttons.Add(new SideButton("Connect to a server", "connect", Connect, isPrimary: true));
                    break;
                case Status.Rejected:
                    buttons.Add(new SideButton("Ask again now", "retry", CheckIn, isPrimary: true));
                    buttons.Add(new SideButton("Connect to another server", "connect", Connect));
                    break;
            }
        }

        if (canAsk)
        {
            buttons.Add(new SideButton("Ask IT for help", "ask", AskForHelp, icon: "message"));
        }

        return buttons;
    }

    private void DrawButton(SideButton button, RectangleF area)
    {
        DrawButtonBox(area, FillOf(button), button.IsPrimary);
        AddSpot(area, button.Id, button.Click);
        var color = button.IsPrimary ? Color.White : Theme.Heading;

        if (isCheckingIn && button.Id is "checkin" or "retry")
        {
            busyButton = area;
            DrawBusyLabel(button.Id == "retry" ? "Trying" : "Checking in", area, color);
        }
        else if (button.Id == "checkin" && DateTime.UtcNow - checkedInAt < CheckedInShows)
        {
            busyButton = area;
            DrawIconLabel("Checked in", "check", area, color);
        }
        else if (button.Icon is not null)
        {
            DrawIconLabel(button.Label, button.Icon, area, color);
        }
        else
        {
            WriteLine(button.Label, BoldFont, color, area, Centered);
        }
    }

    private Color FillOf(SideButton button)
    {
        var isHovered = Hovered == button.Id;
        if (!button.IsPrimary)
        {
            return isHovered ? Theme.Hover : Theme.Button;
        }
        if (Pressed == button.Id)
        {
            return Theme.Mix(Theme.Accent, Color.Black, 0.12f);
        }

        return isHovered ? Theme.Mix(Theme.Accent, Color.White, 0.14f) : Theme.Accent;
    }

    private void DrawIconLabel(string label, string icon, RectangleF area, Color color)
    {
        var width = WidthOf(label, BoldFont) * Zoom + 23 * Zoom;
        var left = area.X + (area.Width - width) / 2;
        var place = new RectangleF(left, area.Y + (area.Height - 15 * Zoom) / 2, 15 * Zoom, 15 * Zoom);
        Icons.Draw(Canvas, icon, place, color, 1.8f);

        var text = new RectangleF(left + 23 * Zoom, area.Y, area.Width, area.Height);
        WriteLine(label, BoldFont, color, text, TextFormatFlags.VerticalCenter);
    }

    private void DrawBusyLabel(string label, RectangleF area, Color color)
    {
        var textWidth = WidthOf(label, BoldFont) * Zoom;
        var width = textWidth + 6 * Zoom + 20 * Zoom;
        var left = area.X + (area.Width - width) / 2;
        var text = new RectangleF(left, area.Y, textWidth + 4 * Zoom, area.Height);
        WriteLine(label, BoldFont, color, text, TextFormatFlags.VerticalCenter);

        for (var i = 0; i < 3; i++)
        {
            using var dot = new SolidBrush(Pulse(i, color));
            var x = left + textWidth + 6 * Zoom + i * 8 * Zoom;
            Canvas.FillEllipse(dot, x, area.Y + area.Height / 2 + 1 * Zoom, 4 * Zoom, 4 * Zoom);
        }
    }

    // three dots light up in turn, each a fifth of a second after the one before
    private static Color Pulse(int dot, Color color)
    {
        const double period = 1400;
        var time = DateTime.UtcNow.TimeOfDay.TotalMilliseconds - dot * 200;
        var at = (time % period + period) % period / period;

        var strength = 0.22;
        if (at < 0.4)
        {
            strength = 0.22 + 0.78 * (at / 0.4);
        }
        else if (at < 0.8)
        {
            strength = 1 - 0.78 * ((at - 0.4) / 0.4);
        }

        return Color.FromArgb((int) (strength * 255), color);
    }

    private void DrawRing()
    {
        var circle = RectangleF.Inflate(ringArea, -4 * Zoom, -4 * Zoom);
        if (status.Blocked)
        {
            using var fill = new SolidBrush(Color.FromArgb(18, Theme.Bad));
            using var line = new Pen(Color.FromArgb(190, Theme.Bad), 3 * Zoom);
            Canvas.FillEllipse(fill, circle);
            Canvas.DrawEllipse(line, circle);
            DrawRingSign("lock", Theme.Bad);
            return;
        }

        var isCounting = status.State is Status.Connected or Status.Unreachable;
        var isWaiting = status.State == Status.Waiting;
        using (var track = new Pen(Theme.Ring, 3 * Zoom))
        {
            if (!isCounting && !isWaiting)
            {
                track.DashStyle = DashStyle.Dot;
                track.Width = 2.5f * Zoom;
            }
            Canvas.DrawEllipse(track, circle);
        }

        if (isCounting)
        {
            DrawCountdown(circle);
        }
        else if (isWaiting)
        {
            DrawWaiting(circle);
        }
        else
        {
            DrawRingState();
        }
    }

    private void DrawRingState()
    {
        switch (status.State)
        {
            case Status.NoServer or Status.Removed:
                DrawRingSign("plug", Theme.Off);
                break;
            case Status.IdentityUnreadable or Status.Rejected:
                DrawRingSign("x", Theme.Bad);
                break;
            case Status.Starting or Status.Refused:
                DrawRingSign("clock", Theme.Warn);
                break;
            default:
                DrawRingSign("clock", Theme.Off);
                break;
        }
    }

    private void DrawRingSign(string icon, Color color)
    {
        DrawRingTitle(-42);
        var center = CenterOf(ringArea);
        Icons.Draw(Canvas, icon, new RectangleF(center.X - 23 * Zoom, center.Y - 8 * Zoom, 46 * Zoom, 46 * Zoom), color, 1.5f);
    }

    private void DrawRingTitle(float fromCenter)
    {
        var top = CenterOf(ringArea).Y + fromCenter * Zoom;
        var area = new RectangleF(ringArea.X + 14 * Zoom, top, ringArea.Width - 28 * Zoom, 22 * Zoom);
        WriteLine(StatusText.Title(status), brandFont, Theme.Heading, area, Centered);
    }

    // the line fills up until the next check-in, with what's left as 4:59 inside
    private void DrawCountdown(RectangleF circle)
    {
        var isConnected = status.State == Status.Connected;
        var now = DateTime.UtcNow;
        var every = Status.Every(status.State).TotalSeconds;
        var next = status.Next ?? (status.CheckedIn ?? now).AddSeconds(every);
        var left = Math.Max(0, Math.Min(every, (next - now).TotalSeconds));
        var sweep = (float) ((every - left) / every * 360);
        var lineStrength = 255;
        var numberStrength = 1f;

        // just checked in, so the line runs full and fades while the new number comes in
        var finished = (now - ringFinishedAt)?.TotalMilliseconds;
        if (finished < 700)
        {
            sweep = 360;
            lineStrength = finished < 350 ? 255 : (int) (255 * (1 - (finished.Value - 350) / 350));
            numberStrength = (float) Math.Min(1, finished.Value / 450);
        }
        else
        {
            ringFinishedAt = null;
        }

        if (sweep > 0.5f && lineStrength > 0)
        {
            using var line = new Pen(Color.FromArgb(lineStrength, isConnected ? Theme.Heading : Theme.Bad), 3 * Zoom)
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round,
            };
            Canvas.DrawArc(line, circle, -90, sweep);
        }

        DrawRingTitle(-51);
        var middle = CenterOf(ringArea).Y;
        var seconds = (int) Math.Ceiling(left);
        var numberArea = new RectangleF(ringArea.X, middle - 31 * Zoom, ringArea.Width, 64 * Zoom);
        var numberColor = Theme.Mix(Theme.Side, Theme.Heading, numberStrength);
        WriteLine($"{seconds / 60}:{seconds % 60:00}", countdownFont, numberColor, numberArea, Centered);

        var untilArea = new RectangleF(ringArea.X, middle + 32 * Zoom, ringArea.Width, 18 * Zoom);
        WriteLine(isConnected ? "until the next check-in" : "until the next try", DetailFont, Theme.Muted, untilArea, Centered);
    }

    // a dot goes round in four seconds, and three more pulse in the middle
    private void DrawWaiting(RectangleF circle)
    {
        var center = CenterOf(ringArea);
        var angle = DateTime.UtcNow.TimeOfDay.TotalMilliseconds % 4000 / 4000 * 2 * Math.PI - Math.PI / 2;
        using (var dot = new SolidBrush(Theme.Heading))
        {
            var x = (float) (center.X + Math.Cos(angle) * circle.Width / 2 - 4 * Zoom);
            var y = (float) (center.Y + Math.Sin(angle) * circle.Width / 2 - 4 * Zoom);
            Canvas.FillEllipse(dot, x, y, 8 * Zoom, 8 * Zoom);
        }

        DrawRingTitle(-42);
        for (var i = 0; i < 3; i++)
        {
            using var dot = new SolidBrush(Pulse(i, Theme.Heading));
            var x = center.X + (i - 1) * 18 * Zoom - 5 * Zoom;
            Canvas.FillEllipse(dot, x, center.Y + 6 * Zoom, 10 * Zoom, 10 * Zoom);
        }
    }

    private static PointF CenterOf(RectangleF area) => new(area.X + area.Width / 2, area.Y + area.Height / 2);

    private sealed class SideButton
    {
        public SideButton(string label, string id, Action click, bool isPrimary = false, string? icon = null)
        {
            Label = label;
            Id = id;
            Click = click;
            IsPrimary = isPrimary;
            Icon = icon;
        }

        public string Label { get; }
        public string Id { get; }
        public Action Click { get; }
        public bool IsPrimary { get; }
        public string? Icon { get; }
    }
}
