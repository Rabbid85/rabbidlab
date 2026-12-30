using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace RabbidLab.Client;

/// <summary>the icon next to the clock, one for each person signed in. A click opens the client's window</summary>
internal sealed class Tray : ApplicationContext
{
    /// <summary>a second copy sets it, so the icon that's there opens its window</summary>
    public const string ShowSignal = @"Local\RabbidLab.Client.Show";

    /// <summary>the service sets it before an update, so the icon goes and lets go of the program file</summary>
    public const string LeaveName = "RabbidLab.Client.Leave";

    public const string UserKey = @"Software\Rabbid Lab\Client";

    private const string ReopenValue = "Reopen";
    private const int LongestHint = 63;

    private readonly NotifyIcon icon;
    private readonly ContextMenuStrip menu = new();
    private readonly ToolStripMenuItem heading = new() { Enabled = false };
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 5000 };
    private readonly Control uiThread = new();
    private readonly EventWaitHandle showSignal = new(false, EventResetMode.AutoReset, ShowSignal);
    private readonly EventWaitHandle leaveSignal = new(false, EventResetMode.AutoReset, $@"Local\{LeaveName}");
    private readonly TaskbarSwitch taskbarSwitch = new();
    private readonly DateTime programWritten = ProgramWritten();

    private ClientWindow? window;
    private BlockedWindow? blockedWindow;
    private DateTime? blockShown;
    private Status? last;
    private Theme theme = Theme.Current(null);
    private StateIcon stateIcon;
    private string? iconMadeFor;

    public Tray(bool open)
    {
        RegisterApplicationRestart("--tray", 0);
        var openItem = new ToolStripMenuItem("Open", null, (_, _) => ShowWindow());
        openItem.Font = new Font(openItem.Font, FontStyle.Bold);
        menu.Items.Add(heading);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(openItem);
        menu.Renderer = new MenuLook(theme);

        stateIcon = new StateIcon(theme, "off");
        icon = new NotifyIcon
        {
            Icon = stateIcon.Icon,
            ContextMenuStrip = menu,
            Visible = true,
        };
        icon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
            {
                ShowWindow();
            }
        };

        uiThread.CreateControl();
        timer.Tick += (_, _) => Refresh();
        timer.Start();
        Refresh();

        // go right away, waiting to be ended leaves a dead icon behind
        SystemEvents.SessionEnding += OnSessionEnding;
        SystemEvents.SessionEnded += OnSessionEnded;
        SystemEvents.UserPreferenceChanged += OnWindowsLookChanged;
        Application.ApplicationExit += (_, _) => icon.Visible = false;
        RunOn(showSignal, () => ShowWindow(), onlyOnce: false);
        RunOn(leaveSignal, Quit, onlyOnce: true);

        var place = Kept(take: true);
        if (open || place is not null)
        {
            ShowWindow(place);
        }
    }

    /// <summary>where the window was when an update closed it a moment ago, or null. take forgets it</summary>
    public static string? Kept(bool take)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(UserKey, writable: take);
            if (key?.GetValue(ReopenValue) is not string kept)
            {
                return null;
            }
            if (take)
            {
                key.DeleteValue(ReopenValue, throwOnMissingValue: false);
            }

            var parts = kept.Split(new[] { ' ' }, 2);
            if (parts.Length < 2 || !long.TryParse(parts[0], out var ticks))
            {
                return null;
            }

            var age = Math.Abs(DateTime.UtcNow.Ticks - ticks);
            return age <= TimeSpan.TicksPerMinute ? parts[1] : null;
        }
        catch (Exception e) when (e is SecurityException or UnauthorizedAccessException or IOException)
        {
            return null;
        }
    }

    private void RunOn(EventWaitHandle signal, Action action, bool onlyOnce)
    {
        ThreadPool.RegisterWaitForSingleObject(signal, (_, _) =>
        {
            try
            {
                uiThread.BeginInvoke(action);
            }
            catch (InvalidOperationException)
            {
                // already closing
            }
        }, null, Timeout.Infinite, onlyOnce);
    }

    private void Refresh()
    {
        if (ProgramWritten() != programWritten)
        {
            LeaveToNewProgram();
            return;
        }

        if (taskbarSwitch.TurnOff())
        {
            icon.Visible = false;
            icon.Visible = true;
        }

        // the service may be writing it right now
        var status = Status.Read() ?? last ?? new Status();
        var lab = StatusText.LabName(status);
        var title = StatusText.Title(status);
        theme = Theme.Current(status.Lab?.Accent);
        Look.Accent = theme.Accent;
        heading.Text = title;
        var hint = $"{lab}: {title}";
        icon.Text = hint.Length > LongestHint ? hint.Substring(0, LongestHint - 3) + "…" : hint;

        DrawIcon(status);
        TellWhatChanged(status, lab);
        last = status;
        if (window is { IsDisposed: false, Visible: true })
        {
            window.ShowStatus(status);
        }
    }

    // replaced by an update, or uninstalled
    private void LeaveToNewProgram()
    {
        try
        {
            if (File.Exists(Application.ExecutablePath))
            {
                Process.Start(new ProcessStartInfo(Application.ExecutablePath, "--tray") { UseShellExecute = false })?.Dispose();
            }
        }
        catch (Exception e) when (e is Win32Exception or IOException or InvalidOperationException)
        {
            // the service starts it within a minute
        }

        Quit();
    }

    private void TellWhatChanged(Status status, string lab)
    {
        if (last?.State == Status.Waiting && status.State == Status.Connected)
        {
            Toast.Show(theme, lab, "This computer was approved and is now connected.");
        }

        // once for each block, it stays up until they close it
        var since = status.BlockedSince ?? DateTime.MinValue;
        if (status.Blocked && blockShown != since)
        {
            blockShown = since;
            blockedWindow?.Close();
            blockedWindow = new BlockedWindow(lab, status.AdminUnblock);
            blockedWindow.FormClosed += (_, _) => blockedWindow = null;
            blockedWindow.Show();
        }
        else if (!status.Blocked && last?.Blocked == true)
        {
            blockShown = null;
            blockedWindow?.Close();
            Toast.Show(theme, lab, "This computer's network is unblocked.");
        }
    }

    // made again only when something in it changed
    private void DrawIcon(Status status)
    {
        var tone = ToneOf(status);
        var ownMark = File.Exists(Logbook.IconFile) ? File.GetLastWriteTimeUtc(Logbook.IconFile).Ticks : 0;
        var madeFor = $"{tone}|{theme.Accent.ToArgb()}|{theme.IsLight}|{ownMark}";
        if (madeFor == iconMadeFor)
        {
            return;
        }

        iconMadeFor = madeFor;
        menu.Renderer = new MenuLook(theme);
        var before = stateIcon;
        stateIcon = new StateIcon(theme, tone);
        icon.Icon = stateIcon.Icon;
        if (window is { IsDisposed: false })
        {
            window.Icon = stateIcon.Icon;
        }

        before.Dispose();
    }

    private static string ToneOf(Status status)
    {
        if (status.Blocked)
        {
            return "bad";
        }

        return status.State switch
        {
            Status.Connected => "ok",
            Status.Waiting or Status.Starting or Status.Refused => "warn",
            Status.Unreachable or Status.IdentityUnreadable => "bad",
            _ => "off",
        };
    }

    // MinValue when it's gone
    private static DateTime ProgramWritten()
    {
        try
        {
            var program = Application.ExecutablePath;
            return File.Exists(program) ? File.GetLastWriteTimeUtc(program) : DateTime.MinValue;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return DateTime.MinValue;
        }
    }

    private void ShowWindow(string? place = null)
    {
        if (window is null || window.IsDisposed)
        {
            window = new ClientWindow((title, text) => Toast.Show(theme, title, text)) { Icon = stateIcon.Icon };
            if (place is not null)
            {
                window.OpenAt(place);
            }
        }

        window.ShowStatus(Status.Read() ?? last ?? new Status());
        window.Show();
        if (window.WindowState == FormWindowState.Minimized)
        {
            window.WindowState = FormWindowState.Normal;
        }

        window.Activate();
    }

    // the icon that starts after the update opens it there again
    private void KeepPlace()
    {
        if (window is not { IsDisposed: false, Visible: true })
        {
            return;
        }

        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(UserKey);
            key.SetValue(ReopenValue, $"{DateTime.UtcNow.Ticks} {window.Place}", RegistryValueKind.String);
        }
        catch (Exception e) when (e is SecurityException or UnauthorizedAccessException or IOException)
        {
            // it still opens from the icon
        }
    }

    private void Quit()
    {
        KeepPlace();
        timer.Stop();
        SystemEvents.SessionEnding -= OnSessionEnding;
        SystemEvents.SessionEnded -= OnSessionEnded;
        SystemEvents.UserPreferenceChanged -= OnWindowsLookChanged;
        icon.Visible = false;
        ExitThread();
    }

    private void OnSessionEnding(object? sender, SessionEndingEventArgs e) => Quit();

    private void OnSessionEnded(object? sender, SessionEndedEventArgs e) => Quit();

    private void OnWindowsLookChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color)
        {
            iconMadeFor = null;
            uiThread.BeginInvoke((Action) Refresh);
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegisterApplicationRestart(string commandLine, int flags);
}
