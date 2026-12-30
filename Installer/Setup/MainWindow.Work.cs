using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace RabbidLab.Setup;

// what to remove, and the page that shows the work being done
public partial class MainWindow
{
    private string workingOn;

    private void FillRemove()
    {
        WorkTitle.Text = $"Removing {Edition.Name}";
        RemoveLead.Text = $"{Edition.Name} {choices.InstalledVersion ?? Engine.Version} is installed on this computer. Select what to remove, and then select Remove.";
        DataPathText.Text = $"Select this option if you plan to reinstall. Settings and saved credentials are retained in {Edition.DataDir} for the new installation.";
        ShowClients();
    }

#if PREVIEW
    // /previewclients=3 is this computer's client and three others
    private void ShowClients()
    {
        if (int.TryParse(CommandLine.ValueOf(App.StartArgs, "previewclients"), out var others))
        {
            DescribeClients(true, others, ClientPlan.UsualDays);
        }
    }
#else
    private async void ShowClients()
    {
        var isHere = await Task.Run(() => ClientHere.Find() != null);
        var (others, days) = await Task.Run(ClientHere.Others);
        DescribeClients(isHere, others, days);
    }
#endif

    // without the server's data nobody can unlock the clients on other computers
    private void DescribeClients(bool isHere, int others, int days)
    {
        if (isHere)
        {
            EverythingText.Text += " The Rabbid Lab client on this computer is connected to this server, so it is uninstalled too.";
        }

        var note = ClientPlan.OthersNote(others, days);
        if (note != null)
        {
            OthersText.Text = note;
            OthersChip.Visibility = Visibility.Visible;
        }
    }

    private async void StartWork()
    {
        working = true;
        WorkHeading.Text = $"Setup is performing the following actions on {Environment.MachineName}";
        engine = new Engine((task, progress) => Dispatcher.Invoke(() =>
        {
            ShowTask(task);
            ShowProgress(progress);
        }));
        var deleteData = EverythingChoice.IsChecked == true;
        Exception error = null;
        try
        {
            await Task.Run(() => Work(deleteData));
        }
        catch (Exception e)
        {
            error = e;
        }

        working = false;
        FinishTask();
        ShowResult(error);
        ShowPage("done");
    }

    private void Work(bool deleteData)
    {
        if (mode == Mode.Install)
        {
            engine.Install(choices);
        }
        else
        {
            engine.Uninstall(deleteData);
        }
    }

    // a new line in the list, and a tick on the one before it
    private void ShowTask(string task)
    {
        task = task.TrimEnd('.', ' ', '…');
        if (task == workingOn)
        {
            return;
        }

        FinishTask();
        workingOn = task;
        var mark = new Border
        {
            Width = 18,
            Height = 18,
            CornerRadius = new CornerRadius(9),
            BorderThickness = new Thickness(2),
            BorderBrush = BrushOf("Soft"),
            Margin = new Thickness(0, 0, 14, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        var text = Text(task, 13);
        text.FontWeight = FontWeights.SemiBold;
        text.VerticalAlignment = VerticalAlignment.Center;

        var row = new DockPanel { Margin = new Thickness(16, 6, 16, 6) };
        row.Children.Add(mark);
        row.Children.Add(text);
        row.Loaded += (_, _) => row.BringIntoView();
        WorkList.Children.Add(row);
    }

    private void FinishTask()
    {
        if (WorkList.Children.Count == 0)
        {
            return;
        }

        var row = (DockPanel) WorkList.Children[WorkList.Children.Count - 1];
        var tick = RoundLines("M4,9 L7.5,12.5 L14,5.5", BrushOf("PanelSolid"), 2.2);
        tick.Width = 18;
        tick.Height = 18;
        var mark = (Border) row.Children[0];
        mark.Background = BrushOf("Green");
        mark.BorderThickness = new Thickness(0);
        mark.Child = tick;

        var text = (TextBlock) row.Children[1];
        text.FontWeight = FontWeights.Normal;
        text.Foreground = BrushOf("Muted");
    }
}
