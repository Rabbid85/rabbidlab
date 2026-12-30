using System;
using System.Drawing;
using System.Windows.Forms;

namespace RabbidLab.Client;

/// <summary>says in the corner that IT took a picture, for six seconds and without taking the focus</summary>
internal sealed class NoteWindow : Form
{
    private const string Note = "Your IT team took a picture of this screen.";
    private const int FromCorner = 16;

    private readonly Timer closing = new() { Interval = 6000 };
    private readonly Font font = new("Segoe UI", 10f);

    public NoteWindow()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        BackColor = Color.FromArgb(32, 32, 32);
        ForeColor = Color.White;
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = font;
        Padding = new Padding(16, 12, 16, 12);

        var text = new Label
        {
            Text = Note,
            AutoSize = true,
            MaximumSize = new Size(320, 0),
            Dock = DockStyle.Fill,
            ForeColor = Color.White,
        };
        Controls.Add(text);
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;

        closing.Tick += (_, _) => Close();
        Click += (_, _) => Close();
        text.Click += (_, _) => Close();
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            const int toolWindow = 0x80;
            const int noActivate = 0x08000000;
            var created = base.CreateParams;
            created.ExStyle |= toolWindow | noActivate;
            return created;
        }
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        var area = Screen.PrimaryScreen.WorkingArea;
        Location = new Point(area.Right - Width - FromCorner, area.Bottom - Height - FromCorner);
        closing.Start();
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            closing.Dispose();
            font.Dispose();
        }
    }
}
