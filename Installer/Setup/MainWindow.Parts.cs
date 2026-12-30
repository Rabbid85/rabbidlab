using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace RabbidLab.Setup;

// pieces that more than one page draws
public partial class MainWindow
{
    // on a square of 24
    private const string CheckIcon = "M5,12 L9.5,16.5 L19,7";
    private const string CopyIcon = "M10,8 H18 A2,2 0 0 1 20,10 V18 A2,2 0 0 1 18,20 H10 A2,2 0 0 1 8,18 V10 A2,2 0 0 1 10,8 Z M16,8 V6 A2,2 0 0 0 14,4 H6 A2,2 0 0 0 4,6 V14 A2,2 0 0 0 6,16 H8";

    private Brush BrushOf(string name) => (Brush) FindResource(name);

    private Style StyleOf(string name) => (Style) FindResource(name);

    private UIElement LineIcon(string lines, string colour)
    {
        var canvas = new Canvas
        {
            Width = 24,
            Height = 24,
        };
        canvas.Children.Add(RoundLines(lines, BrushOf(colour), 2));
        return new Viewbox
        {
            Width = 14,
            Height = 14,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Child = canvas,
        };
    }

    private static Path RoundLines(string lines, Brush stroke, double thickness) => new Path
    {
        Data = Geometry.Parse(lines),
        Stroke = stroke,
        StrokeThickness = thickness,
        StrokeStartLineCap = PenLineCap.Round,
        StrokeEndLineCap = PenLineCap.Round,
        StrokeLineJoin = PenLineJoin.Round,
    };

    private TextBlock Text(string text, double size, string colour = "Text") => new TextBlock
    {
        Text = text,
        FontSize = size,
        Foreground = BrushOf(colour),
    };

    // cut off with dots when it doesn't fit
    private TextBlock Line(string text, double size, string colour = "Text")
    {
        var line = Text(text, size, colour);
        line.TextWrapping = TextWrapping.NoWrap;
        line.TextTrimming = TextTrimming.CharacterEllipsis;
        return line;
    }

    // a number in a circle, for a list of steps
    private static Border Number(int number, double size, double fontSize, FontWeight weight, Brush background, Brush colour) => new Border
    {
        Width = size,
        Height = size,
        CornerRadius = new CornerRadius(size / 2),
        Background = background,
        Child = new TextBlock
        {
            Text = number.ToString(),
            FontSize = fontSize,
            FontWeight = weight,
            Foreground = colour,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        },
    };

    // a thin line above every row but the first
    private Border ListRow(UIElement content, bool isFirst) => new Border
    {
        BorderBrush = BrushOf("RowSep"),
        BorderThickness = new Thickness(0, isFirst ? 0 : 1, 0, 0),
        Child = content,
    };

    // text at the left, and what it is at the right
    private DockPanel LabelledRow(TextBlock text, string label)
    {
        var what = Text(label, 12, "Muted");
        what.VerticalAlignment = VerticalAlignment.Center;
        what.Margin = new Thickness(12, 0, 0, 0);
        DockPanel.SetDock(what, Dock.Right);

        var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
        row.Children.Add(what);
        row.Children.Add(text);
        return row;
    }
}
