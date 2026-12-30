using System;
using System.Drawing;
using System.Threading.Tasks;

namespace RabbidLab.Client;

/// <summary>unblocks the network with the uninstall code, the service checks it</summary>
internal sealed class UnblockWindow : CodeWindow
{
    private static readonly CodeWindowText Texts = new()
    {
        Heading = "Unblock with a code",
        Lead = "Enter the code your IT team gave you for this computer.",
        LeadHeight = 30,
        Label = "Code",
        Button = "Unblock",
        MessageHeight = 46,
    };

    public UnblockWindow(string lab) : base(lab, Texts)
    {
        MinimizeBox = false;
        TopMost = true;
        ClientSize = new Size(440, 260);
    }

    protected override async Task Confirm()
    {
        var code = CodeBox.Text;
        if (code.Trim().Length == 0)
        {
            AskAgain("Enter the code.");
            return;
        }

        SetBusy(true);
        var answer = await Task.Run(() => Pipe.Ask(new PipeAsk { Do = "unblock", Code = code }, TimeSpan.FromSeconds(30)));
        if (IsDisposed)
        {
            return;
        }

        // the tray icon tells them it worked
        if (answer.Ok)
        {
            Close();
            return;
        }

        SetBusy(false);
        AskAgain(answer.Error ?? "The network could not be unblocked.");
    }
}
