using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace RabbidLab.Client;

/// <summary>a small dark window with Windows' own title bar, laid out for 96 dpi</summary>
internal abstract class SmallWindow : Form
{
    private readonly List<Font> fonts = new();
    private readonly Icon icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);

    protected SmallWindow(string title)
    {
        Text = title;
        Icon = icon;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Look.Night;
        ForeColor = Look.Ink;
        Font = NewFont("Segoe UI", 10f);
        AutoScaleMode = AutoScaleMode.None;
    }

    protected Font NewFont(string face, float points, FontStyle style = FontStyle.Regular)
    {
        var font = new Font(face, points, style);
        fonts.Add(font);
        return font;
    }

    /// <summary>a line of text that takes the whole width</summary>
    protected static Label Line(string text, int height) => new()
    {
        Text = text,
        AutoSize = false,
        Height = height,
        Dock = DockStyle.Top,
    };

    /// <summary>at the foot, the first one at the right</summary>
    protected static FlowLayoutPanel ButtonRow(params Button[] buttons)
    {
        var row = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 48,
            Padding = new Padding(0, 12, 0, 0),
            FlowDirection = FlowDirection.RightToLeft,
        };
        row.Controls.AddRange(buttons);
        return row;
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        Look.Fit(this);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Look.DarkTitle(Handle);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            fonts.ForEach(font => font.Dispose());
            icon.Dispose();
        }
    }
}
