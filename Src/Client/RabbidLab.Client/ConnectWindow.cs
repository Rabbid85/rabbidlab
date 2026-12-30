using System;
using System.ComponentModel;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace RabbidLab.Client;

/// <summary>asks for the server's address, connects this computer to it and shows how that goes</summary>
internal sealed class ConnectWindow : SmallWindow
{
    private const int MostSeconds = 30;
    private readonly TextBox server = new();
    private readonly Label note = Line("", 70);
    private readonly Label result = Line("", 62);
    private readonly Button connect = Look.Button("Connect", primary: true);
    private bool isDone;

    public ConnectWindow() : base("Rabbid Lab")
    {
        ClientSize = new Size(460, 300);
        Padding = new Padding(22);

        var title = Line("Connect this computer", 36);
        title.Font = NewFont("Segoe UI", 15f, FontStyle.Bold);
        var lead = Line($"This adds {Machine.Name} to Devices in Rabbid Lab.", 34);
        lead.ForeColor = Look.Muted;
        var caption = Line("Server address", 26);
        caption.ForeColor = Look.Muted;
        caption.Padding = new Padding(0, 6, 0, 0);
        note.Padding = new Padding(0, 6, 0, 0);

        // docked controls stack from the bottom up
        Controls.AddRange(new Control[] { result, note, Look.Box(server), caption, lead, title });
        Controls.Add(Buttons());
        ClientSize = new Size(ClientSize.Width, Padding.Vertical + Controls.Cast<Control>().Sum(control => control.Height));
        Look.Shield(connect);
        if (Settings.Read().PolicyServer is not null)
        {
            SetText(note, "The server is set by Group Policy and can't be changed here.", Look.Amber);
            server.ReadOnly = true;
            server.ForeColor = Look.Muted;
            connect.Enabled = false;
        }
        else
        {
            SetText(note, JoinLink.Typed, Look.Muted);
        }

        server.TextChanged += (_, _) =>
        {
            if (connect.Enabled && !isDone)
            {
                WarnWithoutHttps();
            }
        };
        WarnWithoutHttps();
    }

    private FlowLayoutPanel Buttons()
    {
        var cancel = Look.Button("Cancel", primary: false);
        cancel.Click += (_, _) => Close();
        connect.Click += async (_, _) => await Connect();
        AcceptButton = connect;
        CancelButton = cancel;
        return ButtonRow(connect, cancel);
    }

    private void WarnWithoutHttps()
    {
        var isPlain = server.Text.TrimStart().StartsWith("http://", StringComparison.OrdinalIgnoreCase);
        SetText(result, isPlain ? JoinLink.HttpsOnly : "", Look.Red);
    }

    private static void SetText(Label label, string text, Color color)
    {
        label.Text = text;
        label.ForeColor = color;
    }

    private async Task Connect()
    {
        if (isDone)
        {
            Close();
            return;
        }

        var link = new JoinLink { Server = server.Text.Trim().TrimEnd('/') };
        if ((link.Problem() ?? (link.IsLocked() ? JoinLink.LockedNote : null)) is { } problem)
        {
            SetText(result, problem, Look.Red);
            return;
        }

        connect.Enabled = false;
        SetText(result, "Connecting…", Look.Muted);
        if (await Save(link) is { } notSaved)
        {
            SetText(result, notSaved, Look.Red);
        }
        else
        {
            await ShowProgress(link.Server);
        }

        connect.Enabled = true;
    }

    // null when it worked
    private static async Task<string?> Save(JoinLink link)
    {
        try
        {
            using var elevated = link.StartAsAdministrator();
            await Task.Run(elevated.WaitForExit);
            return elevated.ExitCode == 0 ? null : "Could not save the server address. Try again.";
        }
        catch (Win32Exception)
        {
            return "Administrator permission is required. Click Connect again and select Yes.";
        }
    }

    // the service joins as soon as it's back, and writes how that went to its status
    private async Task ShowProgress(string address)
    {
        for (var second = 0; second < MostSeconds; second++)
        {
            await Task.Delay(1000);
            if (Status.Read() is not { } status || status.Server != address)
            {
                continue;
            }

            if (status.State is Status.Connected or Status.Waiting)
            {
                var text = status.State == Status.Connected
                    ? $"Connected. {Machine.Name} is now listed under Devices in Rabbid Lab."
                    : $"Connected. {Machine.Name} is pending approval. An admin must approve it under Devices in Rabbid Lab.";
                SetText(result, text, Look.Green);
                connect.Text = "Done";
                connect.Image = null;
                isDone = true;
                return;
            }

            if (status.State is Status.Refused or Status.Unreachable or Status.Rejected or Status.IdentityUnreadable)
            {
                var text = string.IsNullOrEmpty(status.Problem) ? status.Describe() : $"{status.Describe()}. {status.Problem}";
                SetText(result, text, Look.Red);
                return;
            }
        }

        SetText(result, "Server address saved. Still connecting. The tray icon shows the connection status.", Look.Muted);
    }
}
