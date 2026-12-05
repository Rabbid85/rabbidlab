using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace RabbidLab.Client;

/// <summary>
/// What the person at a computer sees the moment its network is blocked: a small window in the middle of the screen,
/// with the client's ring in red and a lock in it, that says IT did it and never names the server. It stays until it is
/// closed. Under OK are the ways back: the code IT gives, and, once the computer has gone a day without its server, an
/// administrator of the computer.
/// </summary>
internal sealed class BlockedWindow : Form
{
    public const string Says = "Your IT team has blocked this computer's network. It cannot reach the network or the internet until they unblock it.";
    public const string Gone = "Your IT team has blocked this computer's network. This computer has not reached your IT team's server for a day. An administrator of this computer can unblock it.";

    public BlockedWindow(string lab, bool adminMay)
    {
        Text = lab;
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Look.Night;
        ForeColor = Look.Ink;
        Font = new Font("Segoe UI", 10f);
        AutoScaleMode = AutoScaleMode.None;
        const int wide = 380, side = 30, inner = wide - side * 2;

        var ring = new Panel { Bounds = new Rectangle((wide - 92) / 2, 22, 92, 92), BackColor = Look.Night };
        ring.Paint += (_, e) => Ring(e.Graphics, ring.ClientRectangle);
        var title = new Label { Text = "Network blocked", AutoSize = false, TextAlign = ContentAlignment.MiddleCenter, Font = new Font("Segoe UI Semibold", 15.5f), ForeColor = Look.Ink, Bounds = new Rectangle(side, 134, inner, 32) };
        var words = adminMay ? Gone : Says;
        var high = TextRenderer.MeasureText(words, Font, new Size(inner, int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.HorizontalCenter).Height + 4;
        var text = new Label { Text = words, AutoSize = false, TextAlign = ContentAlignment.TopCenter, ForeColor = Look.Muted, Bounds = new Rectangle(side, 172, inner, high) };
        var y = 172 + high + 22;
        var ok = Look.Button("OK", primary: true);
        Place(ok, y, 40);
        ok.Click += (_, _) => Close();
        y += 48;
        var code = Quiet("Unblock with a code");
        Place(code, y, 34);
        code.Click += (_, _) =>
        {
            Close();
            new UnblockWindow(lab).Show();
        };
        y += 38;
        Controls.AddRange(new Control[] { ring, title, text, ok, code });
        if (adminMay)
        {
            var admin = Quiet("Unblock as an administrator");
            Look.Shield(admin);
            Place(admin, y, 34);
            admin.Click += (_, _) =>
            {
                Close();
                AsAdministrator();
            };
            Controls.Add(admin);
            y += 38;
        }
        ClientSize = new Size(wide, y + 18);
        AcceptButton = ok;
        CancelButton = ok;

        void Place(Button b, int top, int height)
        {
            b.AutoSize = false;
            b.Margin = Padding.Empty;
            b.Bounds = new Rectangle(side, top, inner, height);
        }
    }

    // A button with no frame and quiet words, for what is under OK.
    private static Button Quiet(string text)
    {
        var b = Look.Button(text, primary: false);
        b.BackColor = Look.Night;
        b.ForeColor = Look.Muted;
        b.FlatAppearance.BorderSize = 0;
        b.FlatAppearance.MouseOverBackColor = Look.Field;
        b.FlatAppearance.MouseDownBackColor = Look.Line;
        return b;
    }

    // The client's ring, in red, with a lock in it.
    private static void Ring(Graphics g, Rectangle box)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var r = new RectangleF(box.X + 2, box.Y + 2, box.Width - 4.5f, box.Height - 4.5f);
        using (var fill = new SolidBrush(Color.FromArgb(18, Look.Red)))
        using (var line = new Pen(Color.FromArgb(178, Look.Red), box.Width / 37f))
        {
            g.FillEllipse(fill, r);
            g.DrawEllipse(line, r);
        }
        var s = box.Width * 34f / 92f;
        Glyphs.Draw(g, "lock", new RectangleF(box.X + (box.Width - s) / 2, box.Y + (box.Height - s) / 2, s, s), Look.Red, 1.8f);
    }

    /// <summary>Windows asks for an administrator; the program it starts then asks the service to unblock (--unblock).</summary>
    public static void AsAdministrator()
    {
        try
        {
            Process.Start(new ProcessStartInfo(Application.ExecutablePath, "--unblock") { Verb = "runas", UseShellExecute = true })?.Dispose();
        }
        catch (Win32Exception)
        {
            // No administrator said yes: it stays blocked.
        }
    }

    /// <summary>Started as an administrator (--unblock): the service is asked, and what it said is shown.</summary>
    public static int RunAsAdministrator()
    {
        var answer = Pipe.Ask(new PipeAsk { Do = "unblock-admin" }, TimeSpan.FromSeconds(30));
        MessageBox.Show(answer.Ok ? "This computer's network is unblocked." : answer.Error ?? "The network could not be unblocked.", "Rabbid Lab Client", MessageBoxButtons.OK,
            answer.Ok ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
        return answer.Ok ? 0 : 1;
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        Look.Fit(this);
        CenterToScreen();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Look.DarkTitle(Handle);
    }
}

/// <summary>
/// Unblock with a code: the code IT gives for this computer (its uninstall code), typed by whoever is at it. The service
/// checks it, with no server needed, and takes the block away.
/// </summary>
internal sealed class UnblockWindow : Form
{
    private readonly TextBox code = new() { MaxLength = 40, CharacterCasing = CharacterCasing.Upper };
    private readonly Label said = new() { AutoSize = false, Height = 46, Dock = DockStyle.Top, Padding = new Padding(0, 8, 0, 0) };
    private readonly Button go = Look.Button("Unblock", primary: true);
    private readonly Button cancel = Look.Button("Cancel", primary: false);

    public UnblockWindow(string lab)
    {
        Text = lab;
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        MinimizeBox = false;
        TopMost = true;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Look.Night;
        ForeColor = Look.Ink;
        Font = new Font("Segoe UI", 10f);
        AutoScaleMode = AutoScaleMode.None;
        ClientSize = new Size(440, 260);
        Padding = new Padding(22);

        var title = new Label { Text = "Unblock with a code", AutoSize = false, Height = 36, Dock = DockStyle.Top, Font = new Font("Segoe UI", 15f, FontStyle.Bold) };
        var lead = new Label { Text = "Enter the code your IT team gave you for this computer.", AutoSize = false, Height = 30, Dock = DockStyle.Top, ForeColor = Look.Muted };
        code.Font = new Font("Consolas", 11f);
        var field = Look.Box(code);
        var caption = new Label { Text = "Code", AutoSize = false, Height = 26, Dock = DockStyle.Top, ForeColor = Look.Muted, Padding = new Padding(0, 6, 0, 0) };
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 48, Padding = new Padding(0, 12, 0, 0), FlowDirection = FlowDirection.RightToLeft };
        cancel.Click += (_, _) => Close();
        go.Click += (_, _) => Go();
        buttons.Controls.Add(go);
        buttons.Controls.Add(cancel);
        AcceptButton = go;
        CancelButton = cancel;
        // Top to bottom (docked controls stack in reverse).
        foreach (var c in new Control[] { said, field, caption, lead, title })
        {
            Controls.Add(c);
        }
        Controls.Add(buttons);
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        Look.Fit(this);
        code.Focus();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Look.DarkTitle(Handle);
    }

    private async void Go()
    {
        if (code.Text.Trim().Length == 0)
        {
            Say("Enter the code.");
            code.Focus();
            return;
        }
        go.Enabled = cancel.Enabled = false;
        var typed = code.Text;
        var answer = await Task.Run(() => Pipe.Ask(new PipeAsk { Do = "unblock", Code = typed }, TimeSpan.FromSeconds(30)));
        if (IsDisposed)
        {
            return;
        }
        if (answer.Ok)
        {
            Close(); // the tray icon says it is unblocked, as it does whoever unblocked it
            return;
        }
        go.Enabled = cancel.Enabled = true;
        Say(answer.Error ?? "The network could not be unblocked.");
        code.SelectAll();
        code.Focus();
    }

    private void Say(string text)
    {
        said.Text = text;
        said.ForeColor = Look.Red;
    }
}
