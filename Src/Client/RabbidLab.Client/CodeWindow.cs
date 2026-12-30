using System;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace RabbidLab.Client;

/// <summary>asks for the code IT gave them, what it's good for is up to the window</summary>
internal abstract class CodeWindow : SmallWindow
{
    protected CodeWindow(string title, CodeWindowText text) : base(title)
    {
        Padding = new Padding(22);
        ConfirmButton = Look.Button(text.Button, primary: true);
        MessageLabel.Height = text.MessageHeight;
        CodeBox.Font = NewFont("Consolas", 11f);

        var heading = Line(text.Heading, 36);
        heading.Font = NewFont("Segoe UI", 15f, FontStyle.Bold);
        var lead = Line(text.Lead, text.LeadHeight);
        lead.ForeColor = Look.Muted;
        var label = Line(text.Label, 26);
        label.ForeColor = Look.Muted;
        label.Padding = new Padding(0, 6, 0, 0);

        var buttons = ButtonRow(ConfirmButton, CloseButton);
        CloseButton.Click += (_, _) => Close();
        ConfirmButton.Click += async (_, _) => await Confirm();
        AcceptButton = ConfirmButton;
        CancelButton = CloseButton;

        // docked at the top, so the last one added is on top
        Controls.AddRange(new Control[] { MessageLabel, Look.Box(CodeBox), label, lead, heading, buttons });
    }

    protected TextBox CodeBox { get; } = new() { MaxLength = 40, CharacterCasing = CharacterCasing.Upper };
    protected Button ConfirmButton { get; }
    protected Button CloseButton { get; } = Look.Button("Cancel", primary: false);
    private Label MessageLabel { get; } = new() { AutoSize = false, Dock = DockStyle.Top, Padding = new Padding(0, 8, 0, 0) };

    protected abstract Task Confirm();

    protected void Say(string text, Color color)
    {
        MessageLabel.Text = text;
        MessageLabel.ForeColor = color;
    }

    protected void AskAgain(string problem)
    {
        Say(problem, Look.Red);
        CodeBox.SelectAll();
        CodeBox.Focus();
    }

    protected void SetBusy(bool busy)
    {
        ConfirmButton.Enabled = !busy;
        CloseButton.Enabled = !busy;
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        CodeBox.Focus();
    }
}

internal sealed class CodeWindowText
{
    public string Heading { get; set; } = "";
    public string Lead { get; set; } = "";
    public int LeadHeight { get; set; }
    public string Label { get; set; } = "";
    public string Button { get; set; } = "";
    public int MessageHeight { get; set; }
}
