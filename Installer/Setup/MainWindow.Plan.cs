using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;

namespace RabbidLab.Setup;

// the summary: what Setup is about to do, and with which version
public partial class MainWindow
{
    private sealed class PlannedAction(string verb, string colour, string what, string detail)
    {
        public string Verb { get; } = verb;

        /// <summary>amber stops or replaces something, green is the last one</summary>
        public string Colour { get; } = colour;
        public string What { get; } = what;
        public string Detail { get; } = detail;
    }

    // a newer Setup on GitHub, and whether downloading it was tried
    private SetupUpdate newer;
    private bool newerTried;

    private bool CanDownload => newer != null && !newerTried;

    private string VersionToInstall => CanDownload ? newer.Version : Engine.Version;

    private bool IsRepair => choices.InstalledVersion == VersionToInstall;

    // on the button that starts it
    private string InstallWord
    {
        get
        {
            if (!IsUpdate)
            {
                return "Install";
            }

            return IsRepair ? "Repair" : "Update";
        }
    }

    private bool RedirectsPort80 => choices.Redirect && choices.Port != 80;

    private async void LookForNewer()
    {
        var latest = await Task.Run(SetupUpdate.Latest);

        // too late once the answers have started, the newer Setup would ask them all again
        if (latest != null && latest.IsNewer && at == FirstShown())
        {
            newer = latest;
            DescribeUpdate();
        }
    }

    // the version it's about to install can change while the window is open
    private void DescribeUpdate()
    {
        if (IsUpdate)
        {
            WorkTitle.Text = (IsRepair ? "Repairing " : "Updating ") + Edition.Name;
        }

        if (CanDownload && !IsUpdate)
        {
            ShowNewer($"Rabbid Lab {newer.Version} is available. When you select Next, Setup downloads and installs it instead of version {Engine.Version}.");
        }

        if (IsAt("welcome"))
        {
            Show(at);
        }
    }

    private void ShowNewer(string text)
    {
        NewerText.Text = text;
        NewerChip.Visibility = Visibility.Visible;
        FolderNewerText.Text = text;
        FolderNewerChip.Visibility = Visibility.Visible;
        FitHeight();
    }

    // the newer Setup takes over with the same command line, or this one goes on when it can't be downloaded
    private async Task SwitchToNewer()
    {
        newerTried = true;
        NextButton.IsEnabled = false;
        ShowNewer($"Downloading Rabbid Lab {newer.Version}…");
        try
        {
            var setup = await Task.Run(newer.Download);
            SetupUpdate.Run(setup, App.StartArgs, choices, "/updatedfrom=" + Engine.Version);
            Application.Current.Shutdown(0);
        }
        catch (Exception e) when (SetupUpdate.IsDownloadProblem(e))
        {
            NextButton.IsEnabled = true;
            ShowNewer($"Setup could not download version {newer.Version} ({e.Message.TrimEnd('.')}). To install version {Engine.Version} instead, select {InstallWord}. Rabbid Lab installs the latest update automatically shortly after it starts.");
            DescribeUpdate();
        }
    }

    private void DrawPlan()
    {
        WelcomeTitle.Text = IsUpdate ? $"{InstallWord} {Edition.Name}" : "Ready to install";
        WelcomeLead.Text = PlanLead();
        Plan.Children.Clear();
        Plan.Children.Add(PlanPanel(KeepSettings ? ActionsToUpdate() : ActionsToInstall(), PlanFooter()));

        Facts.Children.Clear();
        if (IsUpdate)
        {
            Facts.Children.Add(Fact("Expected downtime", "Approximately 1 minute", null));
            Facts.Children.Add(VersionFact());
        }

        Facts.Visibility = IsUpdate ? Visibility.Visible : Visibility.Collapsed;
        FitHeight();
    }

    private string PlanLead()
    {
        if (!IsUpdate)
        {
            return (CanDownload ? $"Setup will download version {newer.Version} and install it. " : "")
                + "Review the actions below, and then select Install. To change a setting, select Back.";
        }

        if (IsRepair)
        {
            return $"Version {choices.InstalledVersion} is already installed on this computer. Repair reinstalls the program files and service. Review the actions below, and then select Repair.";
        }

        return $"Version {choices.InstalledVersion} is installed on this computer. "
            + (CanDownload ? $"Setup will download version {newer.Version} and update it. " : $"This package updates it to version {Engine.Version}. ")
            + "Review the actions below, and then select Update.";
    }

    private string PlanFooter()
    {
        if (!IsUpdate)
        {
            return null;
        }

        return KeepSettings ? "No changes are made to the configuration or saved credentials." : "Saved credentials are preserved.";
    }

    private List<PlannedAction> ActionsToUpdate() =>
    [
        new PlannedAction("Stop", "Amber", "Service", Edition.Name),
        ReplaceFiles(),
        new PlannedAction("Start", "Blue", "Service", Edition.Name),
        new PlannedAction("Verify", "Green", "Console", choices.Urls()[0].Url),
    ];

    private PlannedAction ReplaceFiles() => IsRepair
        ? new PlannedAction("Replace", "Amber", "Program files", choices.InstallDir)
        : new PlannedAction("Update", "Blue", "Program files", $"{choices.InstalledVersion}  →  {VersionToInstall}");

    private List<PlannedAction> ActionsToInstall()
    {
        var actions = new List<PlannedAction>();

        void Add(string verb, string what, string detail) => actions.Add(new PlannedAction(verb, "Blue", what, detail));

        if (IsUpdate)
        {
            actions.Add(new PlannedAction("Stop", "Amber", "Service", Edition.Name));
            actions.Add(ReplaceFiles());
        }
        else
        {
            Add("Install", "Program files", choices.InstallDir);
            if (choices.InstallName.Length > 0)
            {
                Add("Name", "Installed apps", $"{choices.InstallName} Server ({Edition.Name}), {choices.InstallName} Client");
            }
        }

        if (choices.Https && choices.CertificateSubject.Length > 0)
        {
            Add("Use", "HTTPS certificate", choices.CertificateSubject);
        }
        else if (choices.Https)
        {
            Add("Create", "HTTPS certificate", "Self-signed certificate for this computer");
        }

        var redirect = RedirectsPort80 ? "  (port 80 redirects here)" : "";
        var unencrypted = choices.Https ? "" : "  (HTTP, unencrypted)";
        Add("Configure", "Console address", choices.Urls()[0].Url + redirect + unencrypted);
        if (choices.Firewall)
        {
            var ports = RedirectsPort80 ? $"{choices.Port} and 80" : choices.Port.ToString();
            Add("Allow", "Windows Firewall", $"Inbound TCP {ports}, Domain and Private profiles");
        }

        if (choices.AddToDns && choices.ExtraName.Length > 0 && ThisComputer.Domain.Length > 0)
        {
            Add("Create", "DNS record", $"{choices.ExtraFullName}, an alias (CNAME) for this computer");
        }

        Add(IsUpdate ? "Update" : "Install", "Windows service", $"{Edition.Name}, Automatic (Delayed Start)");
        if (choices.StartMenu || choices.Desktop)
        {
            Add("Create", "Shortcuts", ShortcutPlaces());
        }

        if (choices.AllowInDefender && defenderWouldBlock)
        {
            Add("Allow", "Microsoft Defender", $"Exclude {choices.InstallDir} from attack surface reduction");
        }

        actions.Add(new PlannedAction("Start", "Green", "Service", "Then verify that the console responds"));
        return actions;
    }

    private Border PlanPanel(List<PlannedAction> actions, string footer)
    {
        var heading = Text("", 12.5, "Muted");
        heading.Inlines.Add(new Run("Setup will perform the following actions on "));
        heading.Inlines.Add(new Run(Environment.MachineName)
        {
            FontWeight = FontWeights.SemiBold,
            Foreground = BrushOf("Text"),
        });

        var list = new StackPanel();
        list.Children.Add(PanelEnd(heading, new Thickness(0, 0, 0, 1)));
        for (var i = 0; i < actions.Count; i++)
        {
            list.Children.Add(ListRow(ActionRow(i + 1, actions[i]), i == 0));
        }

        if (footer != null)
        {
            var text = Text(footer, 12.5, "Green");
            text.Margin = new Thickness(8, 0, 0, 0);
            text.VerticalAlignment = VerticalAlignment.Center;
            var kept = new StackPanel { Orientation = Orientation.Horizontal };
            kept.Children.Add(LineIcon(CheckIcon, "Green"));
            kept.Children.Add(text);
            list.Children.Add(PanelEnd(kept, new Thickness(0, 1, 0, 0)));
        }

        return new Border
        {
            Style = StyleOf("Panel"),
            Child = list,
        };
    }

    // the strip at the top or the bottom of the list
    private Border PanelEnd(UIElement content, Thickness line) => new Border
    {
        BorderBrush = BrushOf("Line"),
        BorderThickness = line,
        Padding = new Thickness(16, 9, 16, 9),
        Child = content,
    };

    private Grid ActionRow(int number, PlannedAction action)
    {
        var circle = Number(number, 20, 11, FontWeights.SemiBold, BrushOf("GhostBack"), BrushOf("Muted"));
        circle.HorizontalAlignment = HorizontalAlignment.Left;
        var verb = Cell(action.Verb, 1, action.Colour);
        verb.FontWeight = FontWeights.SemiBold;
        var detail = Cell(action.Detail, 3, "Text");
        detail.ToolTip = action.Detail;

        var row = new Grid { Margin = new Thickness(16, 7, 16, 7) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(32) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(160) });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.Children.Add(circle);
        row.Children.Add(verb);
        row.Children.Add(Cell(action.What, 2, "Muted"));
        row.Children.Add(detail);
        return row;
    }

    private TextBlock Cell(string text, int column, string colour)
    {
        var cell = Line(text, 13, colour);
        cell.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(cell, column);
        return cell;
    }

    private Border VersionFact()
    {
        var installed = choices.InstalledVersion;
        if (IsRepair)
        {
            return Fact("Installed version", $"{installed} (same as this package)", null);
        }

        // these notes are for this package, not for a newer one
        var notes = CanDownload ? new List<string>() : WhatsNew.Since(installed);
        if (notes.Count == 0)
        {
            return Fact("Installed version", installed, null);
        }

        var more = notes.Count > 1 ? $" (and {notes.Count - 1} more)" : "";
        return Fact($"What’s new in {VersionToInstall}", notes[0] + more, string.Join("\n", notes));
    }

    private Border Fact(string name, string value, string tip)
    {
        var valueLine = Line(value, 13);
        valueLine.FontWeight = FontWeights.SemiBold;
        valueLine.Margin = new Thickness(0, 2, 0, 0);
        var text = new StackPanel();
        text.Children.Add(Text(name, 12, "Muted"));
        text.Children.Add(valueLine);
        return new Border
        {
            CornerRadius = new CornerRadius(8),
            BorderBrush = BrushOf("Line"),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(12, 9, 12, 9),
            Margin = new Thickness(5, 0, 5, 0),
            Child = text,
            ToolTip = tip ?? value,
        };
    }
}
