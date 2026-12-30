using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace RabbidLab.Setup;

// the last page: it worked, or what went wrong and how to fix it
public partial class MainWindow
{
    private StartFix shownFix;

    // null when it worked
    private void ShowResult(Exception error)
    {
        failed = error != null;
        DoneMark.Visibility = failed ? Visibility.Collapsed : Visibility.Visible;
        FailMark.Visibility = failed ? Visibility.Visible : Visibility.Collapsed;
        DevTools.Visibility = mode == Mode.Install && HasDevTools ? Visibility.Visible : Visibility.Collapsed;
        DoneUrls.Visibility = Visibility.Collapsed;
        FixPanel.Visibility = Visibility.Collapsed;
        DoneNext.Visibility = Visibility.Collapsed;
        if (mode == Mode.Uninstall)
        {
            ShowRemoved(error);
        }
        else if (error is ServiceStartException notStarted)
        {
            ShowFix(notStarted.Fix);
        }
        else if (failed)
        {
            ShowFailed(error);
        }
        else
        {
            ShowInstalled();
        }
    }

    private void ShowRemoved(Exception error)
    {
        DoneTitle.Text = failed ? "Removal did not complete" : "Removal complete";
        DoneLead.Text = failed ? error.Message : RemovedText();

        // what's left to remove by hand
        foreach (var message in new[] { engine?.ClientMessage, engine?.LeftoverMessage, engine?.DnsMessage })
        {
            if (message != null)
            {
                DoneLead.Text += " " + message;
            }
        }
    }

    private string RemovedText() => EverythingChoice.IsChecked == true
        ? "Rabbid Lab was removed from this computer, including the program, service, settings, saved credentials, encryption keys, certificate, firewall rule, shortcuts, registry entries and logs."
        : $"The program, service, firewall rule, certificate and shortcuts were removed. Settings and saved credentials are retained in {Edition.DataDir} and are used if Rabbid Lab is reinstalled.";

    private void ShowFailed(Exception error)
    {
        var isStopped = engine?.ServiceLeftStopped == true;
        DoneTitle.Text = "Setup did not complete";
        DoneLead.Text = error.Message;
        DoneNext.Visibility = Visibility.Visible;
        DoneNext.Text = "No data was lost. "
            + (isStopped ? $"The {Edition.Name} service is stopped, and Setup could not start it again. " : "")
            + "Resolve the issue, and then run Setup again. For more information, view the setup log.";
    }

    private void ShowInstalled()
    {
        ShowAddresses();
        DoneNext.Visibility = Visibility.Visible;
        if (IsUpdate)
        {
            DoneTitle.Text = IsRepair ? "Repair complete" : "Update complete";
            DoneLead.Text = $"{Edition.Name} {Engine.Version} is running on this computer. "
                + (KeepSettings ? "Your configuration and saved credentials were preserved." : "The changed settings were applied, and saved credentials were preserved.");
            DoneNext.Text = "";
        }
        else
        {
            var isSelfSigned = choices.Https && choices.CertificateSubject.Length == 0;
            DoneTitle.Text = "Installation complete";
            DoneLead.Text = $"{Edition.Name} {Engine.Version} is installed and running on this computer.";
            DoneNext.Text = Edition.FirstSignIn
                + (isSelfSigned ? " Browsers on other computers display a certificate warning until the certificate is trusted." : "");
        }

        if (engine?.DnsMessage != null)
        {
            DoneNext.Text += " " + engine.DnsMessage;
        }
    }

    private void ShowAddresses()
    {
        DoneUrls.Visibility = Visibility.Visible;
        DoneUrlList.Children.Clear();
        foreach (var (url, what) in choices.Urls())
        {
            DoneUrlList.Children.Add(ListRow(AddressRow(url, what), DoneUrlList.Children.Count == 0));
        }
    }

    private DockPanel AddressRow(string url, string what)
    {
        var copy = new Button
        {
            Style = StyleOf("IconButton"),
            Content = LineIcon(CopyIcon, "Muted"),
            ToolTip = "Copy",
        };
        copy.Click += (_, _) => CopyAddress(copy, url);
        AutomationProperties.SetName(copy, "Copy " + url);
        DockPanel.SetDock(copy, Dock.Right);

        var label = Text("", 12, "Muted");
        label.TextWrapping = TextWrapping.NoWrap;
        label.Margin = new Thickness(12, 0, 8, 0);
        label.VerticalAlignment = VerticalAlignment.Center;
        label.Inlines.Add(new Run(what.Replace(Choices.NeedsRecord, "")));
        if (what.EndsWith(Choices.NeedsRecord, StringComparison.Ordinal))
        {
            label.Inlines.Add(new Run("  ·  requires a DNS record") { Foreground = BrushOf("Amber") });
        }

        DockPanel.SetDock(label, Dock.Right);

        var row = new DockPanel { Margin = new Thickness(16, 4, 10, 4) };
        row.Children.Add(copy);
        row.Children.Add(label);
        row.Children.Add(AddressLink(url));
        return row;
    }

    private TextBlock AddressLink(string url)
    {
        var link = Line(url, 13, "Blue");
        link.Cursor = Cursors.Hand;
        link.ToolTip = "Open " + url;
        link.VerticalAlignment = VerticalAlignment.Center;
        link.MouseEnter += (_, _) => link.TextDecorations = TextDecorations.Underline;
        link.MouseLeave += (_, _) => link.TextDecorations = null;
        link.MouseLeftButtonUp += (_, _) => OpenInBrowser(url);
        return link;
    }

    private void CopyAddress(Button copy, string url)
    {
        if (TryCopy(url))
        {
            copy.Content = LineIcon(CheckIcon, "Green");
            copy.ToolTip = "Copied";
        }
        else
        {
            copy.ToolTip = "The clipboard is in use. Try again.";
        }
    }

    // false while another program has the clipboard open
    private static bool TryCopy(string text)
    {
        try
        {
            Clipboard.SetText(text);
            return true;
        }
        catch (COMException)
        {
            return false;
        }
    }

    // the service didn't start: why, and what to do about it
    private void ShowFix(StartFix fix)
    {
        shownFix = fix;
        DoneTitle.Text = fix.Title;
        DoneLead.Text = fix.Summary;
        FixPanel.Visibility = Visibility.Visible;
        FixSteps.Children.Clear();
        for (var i = 0; i < fix.Steps.Count; i++)
        {
            FixSteps.Children.Add(FixStep(i + 1, fix.Steps[i]));
        }

        AllowButton.Content = fix.AllowText ?? "Allow in Microsoft Defender";
        AllowButton.Visibility = fix.CanAllow ? Visibility.Visible : Visibility.Collapsed;
        AllowButton.IsEnabled = true;
        AllowResult.Visibility = Visibility.Collapsed;

        var canCopy = !string.IsNullOrEmpty(fix.CopyText);
        FixCopyLabel.Visibility = canCopy ? Visibility.Visible : Visibility.Collapsed;
        FixCopyBox.Visibility = FixCopyLabel.Visibility;
        FixCopyLabel.Text = fix.CopyLabel ?? "";
        FixCopyText.Text = fix.CopyText ?? "";
        FixCopyButton.Content = "Copy";
    }

    private DockPanel FixStep(int number, string step)
    {
        var circle = Number(number, 22, 11.5, FontWeights.Bold, BrushOf("Accent"), Brushes.White);
        circle.Margin = new Thickness(0, 0, 12, 0);
        circle.VerticalAlignment = VerticalAlignment.Top;
        var text = Text(step, 13.5);
        text.LineHeight = 20;

        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        row.Children.Add(circle);
        row.Children.Add(text);
        return row;
    }

    private void FixCopy_Click(object sender, RoutedEventArgs e)
    {
        if (TryCopy(FixCopyText.Text))
        {
            FixCopyButton.Content = "Copied";
            return;
        }

        // selected for Ctrl+C
        FixCopyText.Focus();
        FixCopyText.SelectAll();
    }

    // Setup adds the exclusion and starts the service, or only starts it again
    private async void Allow_Click(object sender, RoutedEventArgs e)
    {
        if (working)
        {
            return;
        }

        working = true;
        AllowButton.IsEnabled = false;
        NextButton.IsEnabled = false;
        AllowResult.Visibility = Visibility.Visible;
        AllowResult.Text = shownFix.Retry
            ? "Starting the Rabbid Lab service…"
            : "Adding the Microsoft Defender exclusion and starting the Rabbid Lab service…";
        try
        {
            await Task.Run(() => TryFix(shownFix.Retry));
            ShowResult(null);
        }
        catch (Exception error)
        {
            ShowResult(error);
            ShowLastAttempt();
        }

        working = false;
        ShowPage("done");
    }

    private void TryFix(bool onlyStart)
    {
        if (onlyStart)
        {
            engine.StartAgain(choices);
        }
        else
        {
            engine.AllowAndStart(choices);
        }
    }

    // the same page again still shows that the click did something
    private void ShowLastAttempt()
    {
        AllowResult.Visibility = Visibility.Visible;
        AllowResult.Text = $"Last attempt: {DateTime.Now:t}.";
    }

    private void OpenLog_Click(object sender, RoutedEventArgs e)
    {
        var log = engine?.LogPath ?? ProgramFolder.InstallLog(choices.InstallDir);
        if (File.Exists(log))
        {
            Process.Start("notepad.exe", $"\"{log}\"");
        }
    }

    // Dev, or any Setup started with /devtools
    private static bool HasDevTools => Edition.Dev || CommandLine.Has(App.StartArgs, "devtools");

    private async void DevRemoveExclusion_Click(object sender, RoutedEventArgs e)
    {
        var folder = choices.InstallDir;
        DevResult.Visibility = Visibility.Visible;
        DevResult.Text = "Removing the exclusions…";
        try
        {
            await Task.Run(() => Defender.RemoveExclusions(folder));
            DevResult.Text = $"Defender exclusions removed for {folder}. To test the block, stop the service and run Setup again (Repair).";
        }
        catch (Exception error)
        {
            DevResult.Text = "Could not remove the exclusions: " + error.Message;
        }
    }

    // the page as it is when Defender blocks the service
    private void DevShowBlocked_Click(object sender, RoutedEventArgs e)
    {
        var problem = new StartProblem
        {
            BlockedBy = BlockedBy.DefenderRule,
            Server = ProgramFolder.Server(choices.InstallDir),
            Rule = "01443614-cd74-433a-b99e-2ecdc07bfc25",
        };
        ShowResult(new ServiceStartException(StartFixes.For(problem), null));
        ShowPage("done");
    }
}
