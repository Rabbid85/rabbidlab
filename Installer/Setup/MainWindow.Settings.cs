using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography.X509Certificates;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using WinForms = System.Windows.Forms;

namespace RabbidLab.Setup;

// certificate, folder and shortcuts, and the list of settings an update can change
public partial class MainWindow
{
    // the page that was opened with Change, and what puts its answers back on Cancel
    private string editing;
    private Action putBack;

    // the update uses the answers on the pages, not what is installed
    private bool isEdited;
    private bool defenderWouldBlock;

    private void FillCertificates()
    {
        var wanted = choices.CertificateSubject;
        var isFound = false;
        foreach (var certificate in ConsoleCertificate.Usable())
        {
            var isWanted = !isFound && wanted.Length > 0 && certificate.Subject.IndexOf(wanted, StringComparison.OrdinalIgnoreCase) >= 0;
            isFound |= isWanted;
            CertList.Children.Add(CertificateChoice(certificate, isWanted));
        }

        var hasAny = CertList.Children.Count > 0;
        CertList.Visibility = hasAny ? Visibility.Visible : Visibility.Collapsed;
        CertNone.Visibility = hasAny ? Visibility.Collapsed : Visibility.Visible;

        var ownOrMade = wanted.Length > 0 ? OwnCertChoice : MakeCertChoice;
        (choices.Https ? ownOrMade : HttpChoice).IsChecked = true;
    }

    private RadioButton CertificateChoice(X509Certificate2 certificate, bool isChecked)
    {
        var name = certificate.GetNameInfo(X509NameType.SimpleName, false);
        var issuer = certificate.GetNameInfo(X509NameType.SimpleName, true);
        var text = Line("", 13.5);
        text.Inlines.Add(new Run(name) { FontWeight = FontWeights.SemiBold });
        text.Inlines.Add(new Run($"   Issued by {issuer} · Expires {certificate.NotAfter:MMM d, yyyy}")
        {
            Foreground = BrushOf("Muted"),
            FontSize = 12.5,
        });
        return new RadioButton
        {
            Style = StyleOf("CertChoice"),
            GroupName = "certificate",
            Tag = name,
            Content = text,
            ToolTip = $"{certificate.Subject}\nThumbprint: {certificate.Thumbprint}",
            IsChecked = isChecked,
        };
    }

    private void Security_Changed(object sender, RoutedEventArgs e)
    {
        CertPicker.Visibility = OwnCertChoice.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        ShowUrls();
    }

    private string SaveCertificate()
    {
        var isOwn = OwnCertChoice.IsChecked == true;
        var chosen = CertList.Children.OfType<RadioButton>().FirstOrDefault(choice => choice.IsChecked == true);
        if (isOwn && CertList.Children.Count == 0)
        {
            return "No suitable certificate is installed on this computer. Import a certificate, or select Create a self-signed certificate.";
        }

        if (isOwn && chosen == null)
        {
            return "Select a certificate.";
        }

        choices.Https = HttpChoice.IsChecked != true;
        choices.CertificateSubject = isOwn ? (string) chosen.Tag : "";
        return null;
    }

    private void FillOptions()
    {
        FolderBox.Text = choices.InstallDir;
        DataFolderText.Text = $"Settings and data are stored in {Edition.DataDir}.";
        StartMenuBox.IsChecked = choices.StartMenu;
        DesktopBox.IsChecked = choices.Desktop;
        DefenderBox.IsChecked = choices.AllowInDefender;
        if (IsUpdate)
        {
            FolderBox.IsEnabled = false;
            FolderBrowse.IsEnabled = false;
            FolderBox.ToolTip = "The installation folder cannot be changed during an update.";
        }
    }

    private async void CheckDefender()
    {
        var folder = choices.InstallDir;
        defenderWouldBlock = await Task.Run(() => Defender.WouldBlock(folder));
        DefenderSection.Visibility = defenderWouldBlock ? Visibility.Visible : Visibility.Collapsed;

        // the summary was drawn before this was known
        if (IsAt("welcome"))
        {
            DrawPlan();
        }
    }

    private void ChangeFolder_Click(object sender, RoutedEventArgs e)
    {
        using var dialog = new WinForms.FolderBrowserDialog
        {
            Description = "Select the installation folder for Rabbid Lab.",
            SelectedPath = FolderBox.Text,
        };
        if (dialog.ShowDialog() == WinForms.DialogResult.OK)
        {
            var folder = dialog.SelectedPath;
            var isOurs = folder.EndsWith(Edition.Name, StringComparison.OrdinalIgnoreCase);
            FolderBox.Text = isOurs ? folder : Path.Combine(folder, Edition.Name);
        }
    }

    private string SaveOptions()
    {
        var folder = FolderBox.Text.Trim();
        if (!Choices.IsFullPath(folder))
        {
            return "Enter the full path of the folder, such as C:\\Program Files\\Rabbid Lab.";
        }

        var problem = IsUpdate ? null : ProgramFolder.Problem(folder);
        if (problem != null)
        {
            return problem;
        }

        choices.InstallDir = folder;
        choices.StartMenu = StartMenuBox.IsChecked == true;
        choices.Desktop = DesktopBox.IsChecked == true;
        choices.AllowInDefender = DefenderBox.IsChecked == true;
        return null;
    }

    private void ShowSettings()
    {
        SettingsLead.Text = $"These settings are used when you select {InstallWord}. To change a setting, select Change.";
        SettingsList.Children.Clear();
        AddSetting("Console address", choices.Urls()[0].Url, AddressText(), "address");
        AddSetting("HTTPS certificate", CertificateName(), CertificateText(), "security");
        AddSetting("Installation folder", choices.InstallDir, "The Rabbid Lab program files and service.", "options");
        var hasShortcuts = choices.StartMenu || choices.Desktop;
        var shortcuts = hasShortcuts ? "Available to all users who sign in to this computer." : "No shortcuts are created.";
        AddSetting("Shortcuts", ShortcutPlaces(), shortcuts, "options");
    }

    private string AddressText()
    {
        var redirect = RedirectsPort80 ? " Requests to port 80 are redirected here." : "";
        var firewall = choices.Firewall ? " Allowed through Windows Firewall." : " Windows Firewall is not changed.";
        return $"Port {choices.Port}." + redirect + firewall;
    }

    private string CertificateName()
    {
        if (!choices.Https)
        {
            return "None (HTTP only)";
        }

        return choices.CertificateSubject.Length > 0 ? choices.CertificateSubject : "Self-signed certificate created by Setup";
    }

    private string CertificateText()
    {
        if (!choices.Https)
        {
            return "For testing only. Sign-ins are sent unencrypted.";
        }

        return choices.CertificateSubject.Length > 0
            ? "A certificate installed on this computer."
            : "Browsers on other computers show a security warning until the certificate is trusted.";
    }

    private string ShortcutPlaces()
    {
        if (choices.StartMenu && choices.Desktop)
        {
            return "Start menu and desktop";
        }

        if (choices.StartMenu)
        {
            return "Start menu";
        }

        return choices.Desktop ? "Desktop" : "None";
    }

    private void AddSetting(string name, string value, string more, string page)
    {
        var label = Text(name, 12.5, "Muted");
        label.Margin = new Thickness(0, 1, 0, 0);

        var valueLine = Line(value, 13);
        valueLine.FontWeight = FontWeights.SemiBold;
        valueLine.ToolTip = value;
        var moreText = Text(more, 12, "Muted");
        moreText.Margin = new Thickness(0, 2, 0, 0);
        var text = new StackPanel { Margin = new Thickness(0, 0, 16, 0) };
        text.Children.Add(valueLine);
        text.Children.Add(moreText);
        Grid.SetColumn(text, 1);

        var change = new Button
        {
            Style = StyleOf("LinkButton"),
            Content = "Change",
            Tag = page,
            VerticalAlignment = VerticalAlignment.Top,
        };
        change.Click += Change_Click;
        AutomationProperties.SetName(change, "Change " + name.ToLowerInvariant());
        Grid.SetColumn(change, 2);

        var row = new Grid { Margin = new Thickness(16, 11, 16, 11) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(170) });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(label);
        row.Children.Add(text);
        row.Children.Add(change);
        SettingsList.Children.Add(ListRow(row, SettingsList.Children.Count == 0));
    }

    private void ChangeSettings_Click(object sender, RoutedEventArgs e)
    {
        if (!moving)
        {
            ShowPage("settings");
        }
    }

    private void Change_Click(object sender, RoutedEventArgs e)
    {
        if (moving)
        {
            return;
        }

        editing = (string) ((Button) sender).Tag;
        putBack = RememberAnswers();
        ShowPage(editing);
    }

    private void StopEditing()
    {
        editing = null;
        ShowPage("settings");
    }

    // what every box says now, and the way back to it
    private Action RememberAnswers()
    {
        var boxes = new[] { PortBox, NameBox, FolderBox }
            .Select(box => (Box: box, box.Text))
            .ToList();
        var choicesOnPages = new ToggleButton[]
            {
                DnsBox,
                FirewallBox,
                RedirectBox,
                MakeCertChoice,
                OwnCertChoice,
                HttpChoice,
                StartMenuBox,
                DesktopBox,
                DefenderBox,
            }
            .Concat(CertList.Children.OfType<RadioButton>())
            .Select(choice => (Choice: choice, choice.IsChecked))
            .ToList();
        return () =>
        {
            foreach (var (box, text) in boxes)
            {
                box.Text = text;
            }

            foreach (var (choice, isChecked) in choicesOnPages)
            {
                choice.IsChecked = isChecked;
            }
        };
    }
}
