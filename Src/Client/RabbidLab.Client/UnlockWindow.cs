using System;
using System.Drawing;
using System.Linq;
using System.Security;
using System.Security.Principal;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace RabbidLab.Client;

/// <summary>Uninstall while it's locked. The right code allows it for an hour, and another server too. Runs as an administrator</summary>
internal sealed class UnlockWindow : CodeWindow
{
    private const string AskForIt = "Uninstalling is locked by your administrator. Ask them for this computer's uninstall code.";
    private const string NoCodeYet = "This computer does not have an uninstall code yet. The server assigns one at the next check-in. "
        + "Until then, an admin must allow the uninstall in Rabbid Lab.";

    private bool isUnlocked;
    private Task tellingServer = Task.CompletedTask;

    public UnlockWindow() : this(Removal.CodeCheck is not null)
    {
    }

    private UnlockWindow(bool hasCode) : base("Rabbid Lab Client", Texts(hasCode))
    {
        ClientSize = new Size(460, Padding.Vertical + Controls.Cast<Control>().Sum(control => control.Height));
        if (Removal.Allowed)
        {
            ShowUnlocked(Removal.CodeUntil ?? Removal.Until);
        }
        else if (!hasCode)
        {
            CodeBox.ReadOnly = true;
            ConfirmButton.Enabled = false;
        }
    }

    protected override async Task Confirm()
    {
        if (isUnlocked)
        {
            await Uninstall();
            return;
        }

        try
        {
            if (Removal.UnlockWith(CodeBox.Text) is not { } until)
            {
                AskAgain("The uninstall code is incorrect. Check it and try again.");
                return;
            }

            using (var person = WindowsIdentity.GetCurrent())
            {
                Journal.Write($"The uninstall code was entered on this computer by {person.Name}. "
                    + $"Uninstalling the Rabbid Lab client is allowed until {until.ToLocalTime():g}.");
            }

            // uninstalled while blocked, nothing could ever unblock it
            if (NetBlock.Blocked && NetBlock.Unblock(NetBlock.ByCode) is null)
            {
                Journal.Write("This computer's network was unblocked with its uninstall code.");
            }

            tellingServer = Task.Run(Journal.TellServer);
            ShowUnlocked(until);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or SecurityException)
        {
            Say("Administrator permission is required. Close this window, click Uninstall again, and then select Yes.", Look.Red);
        }
    }

    // gives the server a moment to hear about the code, the client is gone after this
    private async Task Uninstall()
    {
        SetBusy(true);
        await Task.WhenAny(tellingServer, Task.Delay(TimeSpan.FromSeconds(5)));
        SetBusy(false);

        if (Removal.Uninstall(quiet: false))
        {
            Close();
            return;
        }

        Say(Removal.CouldNotStart, Look.Red);
    }

    private void ShowUnlocked(DateTime? until)
    {
        isUnlocked = true;
        CodeBox.ReadOnly = true;
        CodeBox.ForeColor = Look.Muted;
        ConfirmButton.Text = "Uninstall";
        CloseButton.Text = "Close";

        var limit = until is null ? "" : $" until {until.Value.ToLocalTime():t}";
        Say($"Unlocked{limit}. You can uninstall the client now, or connect this computer to a different server.", Look.Green);
    }

    private static CodeWindowText Texts(bool hasCode) => new()
    {
        Heading = "Enter the uninstall code",
        Lead = hasCode ? AskForIt : NoCodeYet,
        LeadHeight = hasCode ? 54 : 78,
        Label = "Uninstall code",
        Button = "Unlock",
        MessageHeight = 62,
    };
}
