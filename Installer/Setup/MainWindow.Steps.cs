using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace RabbidLab.Setup;

// the panel at the left, and how tall the window is
public partial class MainWindow
{
    private enum StepState { Done, Current, ToDo }

    // once it's on screen it stays this size, a longer page scrolls
    private bool isSized;
    private bool isFitting;

    private void ShowSteps()
    {
        InstallRing.Visibility = IsAt("work") ? Visibility.Visible : Visibility.Collapsed;

        var steps = pages.Where(page => !page.IsSkipped()).ToList();
        var current = steps.IndexOf(pages[at]);

        // a page opened with Change isn't a step
        if (current < 0)
        {
            return;
        }

        StepList.Children.Clear();
        for (var i = 0; i < steps.Count; i++)
        {
            StepList.Children.Add(StepRow(steps[i].Step, StateOf(i, current)));
        }

        AutomationProperties.SetName(StepList, $"Step {current + 1} of {steps.Count}: {steps[current].Step}");
    }

    private static StepState StateOf(int step, int current)
    {
        if (step == current)
        {
            return StepState.Current;
        }

        return step < current ? StepState.Done : StepState.ToDo;
    }

    private Border StepRow(string name, StepState state)
    {
        var isCurrent = state == StepState.Current;
        var text = Text(name, 13, StepColour(state));
        text.Margin = new Thickness(11, 0, 0, 0);
        text.VerticalAlignment = VerticalAlignment.Center;
        text.FontWeight = isCurrent ? FontWeights.SemiBold : FontWeights.Normal;

        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(StepMark(state));
        row.Children.Add(text);
        return new Border
        {
            Child = row,
            Padding = new Thickness(8, 6, 8, 6),
            Margin = new Thickness(0, 0, 0, 2),
            CornerRadius = new CornerRadius(7),
            Background = isCurrent ? BrushOf("GhostHover") : Brushes.Transparent,
        };
    }

    private static string StepColour(StepState state)
    {
        switch (state)
        {
            case StepState.Done:
                return "StepDone";
            case StepState.Current:
                return "Title";
            default:
                return "StepTodo";
        }
    }

    // a tick, a dot in a ring, or an empty ring
    private Grid StepMark(StepState state)
    {
        var mark = new Grid
        {
            Width = 18,
            Height = 18,
            VerticalAlignment = VerticalAlignment.Center,
        };
        if (state == StepState.Done)
        {
            mark.Children.Add(new Ellipse { Fill = BrushOf("Accent") });
            mark.Children.Add(RoundLines("M5.2,9.4 L7.9,12 L12.8,6.6", Brushes.White, 1.8));
            return mark;
        }

        mark.Children.Add(new Ellipse
        {
            Stroke = BrushOf(state == StepState.Current ? "Accent" : "LineStrong"),
            StrokeThickness = 1.5,
        });
        if (state == StepState.Current)
        {
            mark.Children.Add(new Ellipse
            {
                Width = 8,
                Height = 8,
                Fill = BrushOf("Accent"),
            });
        }

        return mark;
    }

    private void ShowProgress(double progress)
    {
        var percent = $"{Math.Round(progress * 100)}%";
        WorkBar.Value = progress;
        WorkPercent.Text = percent;
        RingPercent.Text = percent;
        RingArc.Data = Arc(progress);
    }

    // clockwise from the top of the ring
    private static Geometry Arc(double progress)
    {
        if (progress <= 0)
        {
            return Geometry.Empty;
        }

        const double Middle = 56;
        const double Radius = 50.5;

        // a full circle ends where it starts, and draws nothing
        var part = Math.Min(0.9999, progress);
        var angle = part * 2 * Math.PI;
        var figure = new PathFigure { StartPoint = new Point(Middle, Middle - Radius) };
        figure.Segments.Add(new ArcSegment
        {
            Point = new Point(Middle + Radius * Math.Sin(angle), Middle - Radius * Math.Cos(angle)),
            Size = new Size(Radius, Radius),
            IsLargeArc = part > 0.5,
            SweepDirection = SweepDirection.Clockwise,
        });
        return new PathGeometry([figure]);
    }

    // after the layout, a page measured on its own wraps its text wrong
    private void FitHeight()
    {
        if (mode != Mode.Install || isFitting)
        {
            return;
        }

        isFitting = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            isFitting = false;
            GrowToFit();
        }));
    }

    private void GrowToFit()
    {
        if (isSized || mode != Mode.Install || !(pages[at].Element is ScrollViewer page))
        {
            return;
        }

        var missing = page.ExtentHeight - page.ViewportHeight;
        var height = Math.Min(Math.Ceiling(Height + missing), SystemParameters.WorkArea.Height);
        if (missing < 1 || height <= Height)
        {
            return;
        }

        if (IsLoaded)
        {
            // stays in the middle of the screen
            Top = Math.Max(SystemParameters.WorkArea.Top, Top - (height - Height) / 2);
        }

        Height = height;
    }
}
