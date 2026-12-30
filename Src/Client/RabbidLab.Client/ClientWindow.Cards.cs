using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace RabbidLab.Client;

/// <summary>the right side: this computer's name on top, then a card for the computer and one for its client</summary>
internal sealed partial class ClientWindow
{
    private const string CopyAll = "copy";

    private const float CardLeft = 328;
    private const float CardWidth = 524;
    private const float CardHead = 43;
    private const float CardPadding = 4;
    private const float CardFrame = CardHead + 1 + CardPadding * 2;
    private const float CardGap = 24;
    private const float CardsTop = 88;
    private const float CardsBottom = 579;

    // the rest is already at the top of the window
    private static readonly string[] OnTheCard =
    {
        ComputerFacts.Ip,
        ComputerFacts.Domain,
        ComputerFacts.Model,
        ComputerFacts.Serial,
    };

    private List<Fact> computerFacts = new();
    private List<Fact> clientFacts = new();
    private string? copiedFact;

    private void DrawMain()
    {
        using (var line = new Pen(Theme.Line, Zoom))
        {
            Shapes.Fill(Canvas, Scaled(CardLeft, 22, 42, 42), 11 * Zoom, Theme.Card, line);
        }
        Icons.Draw(Canvas, "monitor", Scaled(CardLeft + 11, 33, 20, 20), Theme.Soft);

        var under = $"{ComputerFacts.Windows} · {ComputerFacts.User}";
        WriteLine(Environment.MachineName, nameFont, Theme.Heading, Scaled(384, 23, 400, 24), TextFormatFlags.EndEllipsis);
        WriteLine(under, DetailFont, Theme.Muted, Scaled(384, 47, 400, 18), TextFormatFlags.EndEllipsis);

        DrawTitleButton(Scaled(WindowWidth - 75, 5, 34, 30), "min", "minus", () => WindowState = FormWindowState.Minimized);
        DrawTitleButton(Scaled(WindowWidth - 39, 5, 34, 30), "close", "close", Hide);

        // both cards together fill the window
        var computer = computerFacts.Where(fact => OnTheCard.Contains(fact.Label)).ToList();
        var room = CardsBottom - CardsTop - CardGap - CardFrame * 2;
        var row = (float) Math.Floor(room / (computer.Count + clientFacts.Count));
        var clientTop = CardsTop + CardFrame + computer.Count * row + CardGap;

        DrawCard("This computer", "monitor", CardsTop, row, computer);
        DrawCopyButton();
        DrawCard("Client", "shield", clientTop, row, clientFacts);
    }

    private void DrawCard(string name, string icon, float top, float row, List<Fact> facts)
    {
        using (var line = new Pen(Theme.Line, Math.Max(1, Zoom)))
        {
            var box = Scaled(CardLeft, top, CardWidth, CardFrame + facts.Count * row);
            Shapes.Fill(Canvas, box, 10 * Zoom, Theme.Card, line);
        }
        Icons.Draw(Canvas, icon, Scaled(CardLeft + 17, top + 14, 15, 15), Theme.Soft);
        WriteLine(name, BoldFont, Theme.Heading, Scaled(CardLeft + 42, top, 300, CardHead), TextFormatFlags.VerticalCenter);
        DrawHairline(CardLeft, top + CardHead, CardWidth);

        var y = top + CardHead + 1 + CardPadding;
        foreach (var fact in facts)
        {
            DrawFact(fact, y, row);
            y += row;
            if (fact != facts[facts.Count - 1])
            {
                DrawHairline(CardLeft + 17, y, CardWidth - 34);
            }
        }
    }

    // both cards as text, that's why it sits on the first one
    private void DrawCopyButton()
    {
        var isHovered = Hovered == CopyAll;
        var area = Scaled(CardLeft + CardWidth - 40, CardsTop + 6.5f, 30, 30);
        using (var line = new Pen(Theme.ButtonLine, Zoom))
        {
            Shapes.Fill(Canvas, area, 6 * Zoom, isHovered ? Theme.Hover : Theme.Button, line);
        }

        var place = Scaled(CardLeft + CardWidth - 32.5f, CardsTop + 14, 15, 15);
        Icons.Draw(Canvas, "copy", place, isHovered ? Theme.Heading : Theme.Soft);
        AddSpot(area, CopyAll, CopyForIt);
    }

    private void DrawFact(Fact fact, float top, float height)
    {
        var id = "fact " + fact.Label;
        var area = Scaled(CardLeft + 1, top, CardWidth - 2, height);
        if (Hovered == id)
        {
            using var hover = new SolidBrush(Theme.Hover);
            Canvas.FillRectangle(hover, area);
        }

        const TextFormatFlags middle = TextFormatFlags.VerticalCenter;
        WriteLine(fact.Label, TextFont, Theme.Muted, Scaled(CardLeft + 17, top, 176, height), middle);
        WriteLine(fact.Value, TextFont, Theme.Text, Scaled(CardLeft + 197, top, 268, height), middle | TextFormatFlags.EndEllipsis);
        if (fact.Note is not null)
        {
            var left = CardLeft + 207 + WidthOf(fact.Value, TextFont);
            WriteLine(fact.Note, SmallFont, Theme.Ok, Scaled(left, top, 120, height), middle);
        }

        if (copiedFact == fact.Label)
        {
            WriteLine("Copied", SmallFont, Theme.Ok, Scaled(CardLeft + CardWidth - 77, top, 60, height), middle | TextFormatFlags.Right);
        }
        else if (Hovered == id)
        {
            Icons.Draw(Canvas, "copy", Scaled(CardLeft + CardWidth - 30, top + (height - 13) / 2, 13, 13), Theme.Soft);
        }

        AddSpot(area, id, () => CopyFact(fact));
    }

    // on whole pixels, or it turns into a blur
    private void DrawHairline(float x, float y, float width)
    {
        using var line = new SolidBrush(Theme.Line);
        var left = (float) Math.Round(x * Zoom);
        var top = (float) Math.Round(y * Zoom);
        var height = Math.Max(1, (float) Math.Round(Zoom));
        Canvas.FillRectangle(line, left, top, (float) Math.Round(width * Zoom), height);
    }
}
