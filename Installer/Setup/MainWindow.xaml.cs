using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;

namespace RabbidLab.Setup;

/// <summary>Setup's window, for installing, updating and removing</summary>
public partial class MainWindow : Window
{
    public enum Mode { Install, Uninstall }

    private sealed class Page
    {
        public string Key;
        public string Step;
        public string Next = "Next";
        public FrameworkElement Element;
        public Func<bool> IsSkipped = () => false;
    }

    private readonly Mode mode;
    private readonly Choices choices;
    private readonly List<Page> pages;
    private int at;

    // Next is still looking up a port or a name, a second click does nothing
    private bool moving;
    private bool working;
    private bool failed;
    private Engine engine;

    public MainWindow(Mode mode, Choices choices)
    {
        InitializeComponent();
        this.mode = mode;
        this.choices = choices;
        pages = mode == Mode.Install ? InstallPages() : RemovePages();

        Title = mode == Mode.Install ? $"{Edition.Name} Setup" : $"Remove {Edition.Name}";
        TitleText.Text = Title;
        SideVersion.Text = $"Version {Engine.Version}";
        if (Edition.Dev)
        {
            HeadDevTag.Visibility = Visibility.Visible;
        }

        // a new installation lists every action, and it all has to fit
        Height = mode == Mode.Install ? 560 : 520;
        if (mode == Mode.Install)
        {
            FillInstall();
        }
        else
        {
            FillRemove();
        }

        Show(FirstShown());
        ContentRendered += (_, _) => isSized = true;
    }

    private bool IsUpdate => choices.InstalledVersion != null;

    // an update with nothing changed in the settings
    private bool KeepSettings => IsUpdate && !isEdited;

    protected override void OnClosing(CancelEventArgs e)
    {
        // never halfway through an installation
        e.Cancel = working;
        base.OnClosing(e);
    }

    // an update goes straight to the summary, unless the license or the notice changed
    private List<Page> InstallPages() =>
    [
        new Page { Key = "license", Step = "License agreement", Element = LicensePage, IsSkipped = () => isLicenseAccepted },
        new Page { Key = "notice", Step = "Use at your own risk", Element = NoticePage, IsSkipped = () => isNoticeAccepted },
        new Page { Key = "name", Step = "Name this install", Element = NamePage, IsSkipped = () => IsUpdate },
        new Page { Key = "options", Step = "Installation options", Element = OptionsPage, IsSkipped = () => IsUpdate },
        new Page { Key = "address", Step = "Console address", Element = AddressPage, IsSkipped = () => IsUpdate },
        new Page { Key = "security", Step = "HTTPS certificate", Element = SecurityPage, IsSkipped = () => IsUpdate },
        new Page { Key = "welcome", Step = "Ready to install", Element = WelcomePage },
        new Page { Key = "settings", Step = "Settings", Next = "Done", Element = SettingsPage, IsSkipped = () => true },
        new Page { Key = "work", Step = "Installing", Element = WorkPage },
        new Page { Key = "done", Step = "Done", Element = DonePage },
    ];

    private List<Page> RemovePages() =>
    [
        new Page { Key = "remove", Step = "What to remove", Next = "Remove", Element = RemovePage },
        new Page { Key = "work", Step = "Removing", Element = WorkPage },
        new Page { Key = "done", Step = "Done", Element = DonePage },
    ];

    private void FillInstall()
    {
        WorkTitle.Text = $"Installing {Edition.Name}";
        if (choices.Company != null)
        {
            PresetChip.Visibility = Visibility.Visible;
            PresetText.Text = $"This installation is preconfigured for {choices.Company} from an answer file. Review the actions below before you continue.";
        }

        FillAgreements();
        FillAddress();
        FillCertificates();
        FillName();
        FillOptions();
        DescribeUpdate();
        if (!App.StartArgs.Contains("--snapshot"))
        {
            LookAround();
        }
    }

    // none of these hold up the window, each fills in its part when it knows
    private void LookAround()
    {
        var replaced = CommandLine.ValueOf(App.StartArgs, "updatedfrom");
        if (!string.IsNullOrEmpty(replaced) && !IsUpdate)
        {
            ShowNewer($"Setup downloaded the latest version, Rabbid Lab {Engine.Version}.");
        }
        else if (!CommandLine.Has(App.StartArgs, SetupUpdate.NoCheck))
        {
            LookForNewer();
        }

        // port 80 is never Dev's
        if (!Edition.Dev)
        {
            CheckRedirectPort();
        }

        CheckDefender();
    }

    private bool IsAt(string key) => pages[at].Key == key;

    private void ShowPage(string key) => Show(pages.FindIndex(page => page.Key == key));

    private void Show(int index)
    {
        at = index;
        var page = pages[at];
        foreach (var other in pages)
        {
            other.Element.Visibility = other == page ? Visibility.Visible : Visibility.Collapsed;
        }

        ShowButtons(page);
        switch (page.Key)
        {
            case "address":
                ShowUrls();
                break;
            case "welcome":
                DrawPlan();
                break;
            case "settings":
                ShowSettings();
                break;
        }

        ShowSteps();
        FitHeight();
    }

    private void ShowButtons(Page page)
    {
        var isWork = page.Key == "work";
        var isDone = page.Key == "done";
        var isInstalled = isDone && mode == Mode.Install && !failed;
        var isSummary = page.Key == "welcome" && mode == Mode.Install;

        NextButton.Content = NextText(page);
        NextButton.Visibility = isWork ? Visibility.Hidden : Visibility.Visible;
        NextButton.IsEnabled = IsAgreed(page.Key);
        BackButton.Content = BackText(isInstalled);
        BackButton.Visibility = isWork || page.Key == "settings" || (isDone && !isInstalled) ? Visibility.Collapsed : Visibility.Visible;

        // a new installation went through every setting already
        SettingsButton.Visibility = isSummary && IsUpdate ? Visibility.Visible : Visibility.Collapsed;
        CloseButton.IsEnabled = !isWork;
        LogButton.Visibility = isDone && failed ? Visibility.Visible : Visibility.Collapsed;
        Problem.Text = "";
    }

    private string NextText(Page page)
    {
        if (page.Key == "done")
        {
            return mode == Mode.Install && !failed ? $"Open {Edition.Name}" : "Close";
        }

        return page.Key == "welcome" ? InstallWord : page.Next;
    }

    private string BackText(bool isInstalled)
    {
        if (editing != null || at == FirstShown())
        {
            return "Cancel";
        }

        return isInstalled ? "Close" : "Back";
    }

    private int FirstShown() => NextShown(-1);

    private int NextShown(int from) => pages.FindIndex(from + 1, page => !page.IsSkipped());

    private async void Next_Click(object sender, RoutedEventArgs e)
    {
        if (moving || working)
        {
            return;
        }

        moving = true;
        try
        {
            await Next();
        }
        finally
        {
            moving = false;
        }
    }

    private async Task Next()
    {
        var problem = await Save(pages[at].Key);
        Problem.Text = problem ?? "";
        if (problem != null)
        {
            return;
        }

        if (editing != null)
        {
            isEdited = true;
            StopEditing();
        }
        else if (IsAt("settings"))
        {
            ShowPage("welcome");
        }
        else if (at == FirstShown() && CanDownload)
        {
            await SwitchToNewer();
        }
        else if (IsAt("done"))
        {
            OpenConsole();
            Close();
        }
        else
        {
            await GoOn();
        }
    }

    private async Task GoOn()
    {
        var next = NextShown(at);
        var isWork = pages[next].Key == "work";
        if (isWork && mode == Mode.Install)
        {
            if (KeepSettings)
            {
                choices.UseInstalledSettings();
            }

            // for the last page's list, the address page may not have been open
            choices.NameInDns = choices.NameInDns || await LeadsHere(choices.ExtraFullName);
        }

        Show(next);
        if (isWork)
        {
            StartWork();
        }
    }

    private void Back_Click(object sender, RoutedEventArgs e)
    {
        if (moving)
        {
            return;
        }

        if (editing != null)
        {
            putBack();
            StopEditing();
        }
        else if (at == FirstShown() || IsAt("done"))
        {
            Close();
        }
        else
        {
            Show(pages.FindLastIndex(at - 1, page => !page.IsSkipped()));
        }
    }

    // into the choices, or why it can't be
    private async Task<string> Save(string key)
    {
        switch (key)
        {
            case "name":
                return SaveName();
            case "address":
                return await SaveAddress();
            case "security":
                return SaveCertificate();
            case "options":
                return SaveOptions();
            default:
                return null;
        }
    }

    private void OpenConsole()
    {
        if (mode == Mode.Install && !failed)
        {
            OpenInBrowser(choices.LocalUrl);
        }
    }

    private static void OpenInBrowser(string url)
    {
        try
        {
            Process.Start(url);
        }
        catch (Exception e) when (e is Win32Exception || e is FileNotFoundException)
        {
            // no browser, the address is on screen
        }
    }

    private void Minimise_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
