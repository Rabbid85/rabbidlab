using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace RabbidLab.Client;

/// <summary>comes up when IT blocks this computer's network, and stays until it's closed</summary>
internal sealed class BlockedWindow : SmallWindow
{
    public const string Explanation = "Your IT team has blocked this computer's network. "
        + "It cannot reach the network or the internet until they unblock it.";

    /// <summary>after a day without the server</summary>
    public const string AdminExplanation = "Your IT team has blocked this computer's network. "
        + "This computer has not reached your IT team's server for a day. An administrator of this computer can unblock it.";

    private const int WindowWidth = 380;
    private const int Side = 30;
    private const int Inside = WindowWidth - Side * 2;
    private const int RingSize = 92;

    public BlockedWindow(string lab, bool adminCanUnblock) : base(lab)
    {
        MinimizeBox = false;
        ShowInTaskbar = false;
        TopMost = true;

        var explanation = adminCanUnblock ? AdminExplanation : Explanation;
        const TextFormatFlags wrapped = TextFormatFlags.WordBreak | TextFormatFlags.HorizontalCenter;
        var height = TextRenderer.MeasureText(explanation, Font, new Size(Inside, int.MaxValue), wrapped).Height + 4;

        var ring = new Panel { Bounds = new Rectangle((WindowWidth - RingSize) / 2, 22, RingSize, RingSize), BackColor = Look.Night };
        ring.Paint += (_, e) => DrawRing(e.Graphics, ring.ClientRectangle);
        var title = new Label
        {
            Text = "Network blocked",
            AutoSize = false,
            TextAlign = ContentAlignment.MiddleCenter,
            Font = NewFont("Segoe UI Semibold", 15.5f),
            ForeColor = Look.Ink,
            Bounds = new Rectangle(Side, 134, Inside, 32),
        };
        var text = new Label
        {
            Text = explanation,
            AutoSize = false,
            TextAlign = ContentAlignment.TopCenter,
            ForeColor = Look.Muted,
            Bounds = new Rectangle(Side, 172, Inside, height),
        };
        Controls.AddRange(new Control[] { ring, title, text });

        var y = 172 + height + 22;
        var ok = Look.Button("OK", primary: true);
        AddButton(ok, y, 40, () => { });
        y += 48;

        AddButton(QuietButton("Unblock with a code"), y, 34, () => new UnblockWindow(lab).Show());
        y += 38;

        if (adminCanUnblock)
        {
            var admin = QuietButton("Unblock as an administrator");
            Look.Shield(admin);
            AddButton(admin, y, 34, AskAdministrator);
            y += 38;
        }

        ClientSize = new Size(WindowWidth, y + 18);
        AcceptButton = ok;
        CancelButton = ok;
    }

    public static void AskAdministrator() => Elevation.TryStart("--unblock");

    /// <summary>--unblock, already an administrator. Asks the service and shows its answer</summary>
    public static int RunAsAdministrator()
    {
        var answer = Pipe.Ask(new PipeAsk { Do = "unblock-admin" }, TimeSpan.FromSeconds(30));
        var text = answer.Ok ? "This computer's network is unblocked." : answer.Error ?? "The network could not be unblocked.";
        var icon = answer.Ok ? MessageBoxIcon.Information : MessageBoxIcon.Warning;
        MessageBox.Show(text, "Rabbid Lab Client", MessageBoxButtons.OK, icon);
        return answer.Ok ? 0 : 1;
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        CenterToScreen();
    }

    // every button closes it first
    private void AddButton(Button button, int top, int height, Action click)
    {
        button.AutoSize = false;
        button.Margin = Padding.Empty;
        button.Bounds = new Rectangle(Side, top, Inside, height);
        button.Click += (_, _) =>
        {
            Close();
            click();
        };
        Controls.Add(button);
    }

    private static Button QuietButton(string text)
    {
        var button = Look.Button(text, primary: false);
        button.BackColor = Look.Night;
        button.ForeColor = Look.Muted;
        button.FlatAppearance.BorderSize = 0;
        button.FlatAppearance.MouseOverBackColor = Look.Field;
        button.FlatAppearance.MouseDownBackColor = Look.Line;
        return button;
    }

    private static void DrawRing(Graphics canvas, Rectangle box)
    {
        canvas.SmoothingMode = SmoothingMode.AntiAlias;
        var circle = new RectangleF(box.X + 2, box.Y + 2, box.Width - 4.5f, box.Height - 4.5f);
        using (var fill = new SolidBrush(Color.FromArgb(18, Look.Red)))
        using (var line = new Pen(Color.FromArgb(178, Look.Red), box.Width / 37f))
        {
            canvas.FillEllipse(fill, circle);
            canvas.DrawEllipse(line, circle);
        }

        var size = box.Width * 34f / RingSize;
        var place = new RectangleF(box.X + (box.Width - size) / 2, box.Y + (box.Height - size) / 2, size, size);
        Icons.Draw(canvas, "lock", place, Look.Red, 1.8f);
    }
}
