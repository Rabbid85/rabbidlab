using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace RabbidLab.Client;

/// <summary>what the buttons do</summary>
internal sealed partial class ClientWindow
{
    private AskWindow? askWindow;

    private async void CheckIn()
    {
        if (isCheckingIn)
        {
            return;
        }

        isCheckingIn = true;
        timer.Interval = FastTick;
        Invalidate();

        var before = status.CheckedIn;
        var answer = await Task.Run(() => Pipe.Ask(new PipeAsk { Do = "checkin" }, TimeSpan.FromSeconds(5)));
        var after = answer.Ok ? await WaitForRound(before) : null;
        isCheckingIn = false;
        if (IsDisposed)
        {
            return;
        }

        if (after is not null)
        {
            ShowStatus(after);
        }
        if (!answer.Ok)
        {
            toast(StatusText.LabName(status), answer.Error ?? "Could not check in.");
        }
        else if (after?.State == Status.Connected && after.CheckedIn != before)
        {
            checkedInAt = DateTime.UtcNow;
        }
        else if (after?.State == Status.Unreachable)
        {
            toast(StatusText.LabName(status), "Still cannot reach the server. It tries again every minute.");
        }

        Invalidate();
    }

    // twenty seconds for the service to check in, or to fail and plan the next try
    private static async Task<Status?> WaitForRound(DateTime? before)
    {
        Status? now = null;
        for (var i = 0; i < 40; i++)
        {
            await Task.Delay(500);
            now = Status.Read();
            if (now is null)
            {
                continue;
            }

            var hasFailed = now.State == Status.Unreachable && now.Next > DateTime.UtcNow.AddSeconds(30);
            if (now.CheckedIn != before || hasFailed)
            {
                break;
            }
        }

        return now;
    }

    private void Connect() => new ConnectWindow().Show();

    private void UnblockWithCode() => new UnblockWindow(StatusText.LabName(status)).Show();

    private void Uninstall()
    {
        if (!Removal.Allowed)
        {
            Elevation.TryStart("--unlock");
            return;
        }

        const string question = "Uninstall the Rabbid Lab client from this computer? It leaves Rabbid Lab and stops checking in.";
        const MessageBoxDefaultButton no = MessageBoxDefaultButton.Button2;
        var lab = StatusText.LabName(status);
        if (MessageBox.Show(this, question, lab, MessageBoxButtons.YesNo, MessageBoxIcon.Question, no) != DialogResult.Yes)
        {
            return;
        }

        if (!Removal.Uninstall(quiet: false))
        {
            MessageBox.Show(this, Removal.CouldNotStart, lab, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void CopyForIt()
    {
        var client = new List<Fact> { new("Status", StatusText.Title(status)) };
        client.AddRange(clientFacts);

        var text = AsText("This computer", computerFacts) + Environment.NewLine + Environment.NewLine + AsText("Client", client);
        if (Copy(text))
        {
            toast("Copied", "Paste it into your email or ticket to IT.");
        }
    }

    private static string AsText(string heading, List<Fact> facts)
    {
        var lines = new List<string> { heading };
        foreach (var fact in facts)
        {
            var note = fact.Note is null ? "" : $" ({fact.Note.ToLowerInvariant()})";
            lines.Add($"{fact.Label}: {fact.Value}{note}");
        }

        return string.Join(Environment.NewLine, lines);
    }

    private async void CopyFact(Fact fact)
    {
        if (!Copy(fact.Value))
        {
            return;
        }

        copiedFact = fact.Label;
        Invalidate();

        await Task.Delay(1300);
        if (copiedFact == fact.Label && !IsDisposed)
        {
            copiedFact = null;
            Invalidate();
        }
    }

    private bool Copy(string text)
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

    private void AskForHelp()
    {
        if (askWindow is { IsDisposed: false })
        {
            askWindow.Activate();
            return;
        }

        var version = clientFacts.First(fact => fact.Label == ComputerFacts.Version);
        var lastCheckIn = clientFacts.First(fact => fact.Label == ComputerFacts.LastCheckIn);
        var facts = new List<Fact>(computerFacts) { new("Client version", version.Value), lastCheckIn };

        askWindow = new AskWindow(Theme, status.Help?.Pictures ?? "all", facts, toast) { Owner = this };
        askWindow.FormClosed += (_, _) => askWindow = null;
        askWindow.Show(this);
    }
}
