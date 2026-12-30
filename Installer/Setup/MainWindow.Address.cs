using System;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace RabbidLab.Setup;

// the console address: port, host name, DNS and the redirect from port 80
public partial class MainWindow
{
    // starts over with every key, one lookup when the typing stops
    private readonly DispatcherTimer lookup = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
    private int dnsChecks;

    // the name that turned out to lead to this computer already
    private string nameHere = "";

    // null while it's free
    private string port80User;

    // without spaces or a dot at the end
    private string TypedName => NameBox.Text.Trim().TrimEnd('.').ToLowerInvariant();

    private bool WantsRecord => DnsBox.Visibility == Visibility.Visible && DnsBox.IsChecked == true;

    private void FillAddress()
    {
        lookup.Tick += Lookup_Tick;
        PortBox.Text = choices.Port.ToString();
        NameBox.Text = choices.ExtraName;
        DnsBox.IsChecked = choices.AddToDns || choices.ConfigFile == null;
        FirewallBox.IsChecked = choices.Firewall;
        RedirectBox.IsChecked = choices.Redirect;
        if (Edition.Dev)
        {
            RedirectBox.Visibility = Visibility.Collapsed;
        }
    }

    private async Task<string> SaveAddress()
    {
        var name = TypedName;
        if (!int.TryParse(PortBox.Text.Trim(), out var port) || port < 1 || port > 65535)
        {
            return $"Enter a port number between 1 and 65535. The default port is {Edition.DefaultPort}.";
        }

        // Windows can take a few seconds to say
        var user = await Task.Run(() => PortUse.UsedBy(port));
        if (user != null)
        {
            return $"Port {port} is in use by {user} on this computer. Enter a different port, such as 9443.";
        }

        // a short name needs a domain to put it in
        var isComplete = name.Contains(".") || ThisComputer.Domain.Length > 0;
        if (name.Length > 0 && (!Choices.IsDnsName(name) || !isComplete))
        {
            return "The host name is not valid. Enter a name such as rabbidlab or lab.home.lan, or leave the field blank.";
        }

        choices.Port = port;
        choices.ExtraName = name;
        choices.AddToDns = WantsRecord;
        choices.NameInDns = name.Length > 0 && nameHere == name;
        choices.Firewall = FirewallBox.IsChecked == true;
        choices.Redirect = RedirectBox.IsChecked == true;
        return null;
    }

    // the name, the computer's name and one IP address, the last page has them all
    private void ShowUrls()
    {
        var typed = new Choices
        {
            Port = int.TryParse(PortBox.Text.Trim(), out var port) && port > 0 && port < 65536 ? port : choices.Port,
            ExtraName = TypedName,
            AddToDns = WantsRecord,
            NameInDns = nameHere.Length > 0,
            Https = HttpChoice.IsChecked != true,
        };
        var urls = typed.Urls();
        if (typed.ExtraName.Length > 0)
        {
            urls = urls.Where((url, i) => i == 0 || url.What == "Computer name" || url.What == "IP address").ToList();
        }

        UrlList.Children.Clear();
        foreach (var (url, what) in urls.Take(3))
        {
            UrlList.Children.Add(LabelledRow(Line(url, 13, "Blue"), what));
        }

        FitHeight();
    }

    private void Address_Changed(object sender, TextChangedEventArgs e)
    {
        ShowUrls();
        if (sender == NameBox)
        {
            lookup.Stop();
            lookup.Start();
            ShowRedirect();
        }
    }

    private void Dns_Changed(object sender, RoutedEventArgs e) => ShowUrls();

    private async void CheckRedirectPort()
    {
        port80User = await Task.Run(() => PortUse.UsedBy(80));
        ShowRedirect();
    }

    // the Windows HTTP service shares port 80 by host name, any other program keeps it to itself
    private void ShowRedirect()
    {
        if (port80User == null)
        {
            return;
        }

        var name = TypedName;
        var canRedirect = port80User == PortUse.HttpSys && IsOwnName(name);
        if (RedirectBox.IsEnabled != canRedirect)
        {
            RedirectBox.IsEnabled = canRedirect;
            RedirectBox.IsChecked = canRedirect && choices.Redirect;
        }

        RedirectNote.Text = RedirectText(name, canRedirect);
        RedirectNote.Visibility = Visibility.Visible;
    }

    // a name that nothing else on this computer answers to
    private static bool IsOwnName(string name)
    {
        return Choices.IsDnsName(name)
            && !IPAddress.TryParse(name, out _)
            && name != ThisComputer.ShortName
            && name != "localhost";
    }

    private string RedirectText(string name, bool canRedirect)
    {
        if (port80User != PortUse.HttpSys)
        {
            return $"Not available. Port 80 is in use by {port80User}.";
        }

        return canRedirect
            ? $"Port 80 is shared with {PortUse.HttpSys}. Only requests for http://{name} are redirected. Other host names are not affected."
            : $"Enter a host name above to use this option. Port 80 is shared with {PortUse.HttpSys}, so only requests for that host name can be redirected.";
    }

    private async void Lookup_Tick(object sender, EventArgs e)
    {
        lookup.Stop();
        var name = TypedName;
        var typed = new Choices { ExtraName = name };
        var (found, where) = await Task.Run(() => LookUp(typed.ExtraFullName));

        // still the same name
        if (name == TypedName)
        {
            ShowDns(typed, found, where);
        }
    }

    private static (DnsAlias.Found Found, string Where) LookUp(string name) =>
        Choices.IsDnsName(name) ? DnsAlias.Lookup(name) : (DnsAlias.Found.Nothing, "");

    private static async Task<bool> LeadsHere(string name)
    {
        var (found, _) = await Task.Run(() => LookUp(name));
        return found == DnsAlias.Found.ThisServer;
    }

    // offers to add the name when it's missing in this computer's domain, and says why not otherwise
    private void ShowDns(Choices typed, DnsAlias.Found found, string where)
    {
        var name = typed.ExtraFullName;
        nameHere = found == DnsAlias.Found.ThisServer ? typed.ExtraName : "";
        if (!Choices.IsDnsName(name))
        {
            ShowDnsNote("", "Muted");
        }
        else if (found == DnsAlias.Found.ThisServer)
        {
            ShowDnsNote($"✓ {name} already resolves to this computer.", "Green");
        }
        else if (found == DnsAlias.Found.Elsewhere)
        {
            ShowDnsNote($"{name} already resolves to {where}, which is not this computer. Choose a different name, or update the record on the DNS server.", "Amber");
        }
        else if (ThisComputer.Domain.Length == 0)
        {
            ShowDnsNote($"Create a host (A) or alias (CNAME) record for {name} that points to this computer.", "Muted");
        }
        else
        {
            DnsNote.Visibility = Visibility.Collapsed;
            DnsTitle.Text = $"Create a DNS alias (CNAME) record for {name}";
            DnsBox.Visibility = Visibility.Visible;
            ShowUrls();
            if (!isSnapshot)
            {
                CheckRecord(typed);
            }
        }
    }

    // instead of the tick box
    private void ShowDnsNote(string text, string colour)
    {
        // a check that's still running is about another name
        dnsChecks++;
        ShowDnsCheck("", "Muted");
        DnsBox.Visibility = Visibility.Collapsed;
        ShowNote(DnsNote, text, colour);
        ShowUrls();
    }

    private void ShowDnsCheck(string text, string colour)
    {
        ShowNote(DnsCheck, text, colour);
        FitHeight();
    }

    private void ShowNote(TextBlock note, string text, string colour)
    {
        note.Text = text;
        note.Foreground = BrushOf(colour);
        note.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // whether the domain's DNS server would take the record, before the installation counts on it
    private async void CheckRecord(Choices typed)
    {
        var check = ++dnsChecks;
        DnsBox.IsEnabled = true;
        ShowDnsCheck("Checking whether Setup can create the DNS record…", "Muted");
        var (verdict, message) = await Task.Run(() => DnsAlias.Check(typed.ExtraFullName));

        // another name was typed since
        if (check != dnsChecks)
        {
            return;
        }

        switch (verdict)
        {
            case DnsVerdict.CanAdd:
                ShowDnsCheck("✓ " + message, "Green");
                break;
            case DnsVerdict.NoRights:
            case DnsVerdict.Unreachable:
                DnsBox.IsChecked = false;
                DnsBox.IsEnabled = false;
                ShowDnsCheck(message, "Amber");
                break;
            case DnsVerdict.AlreadyHere:
                DnsBox.IsChecked = false;
                nameHere = typed.ExtraName;
                ShowDnsNote("✓ " + message, "Green");
                break;
            default:
                DnsBox.IsChecked = false;
                nameHere = "";
                ShowDnsNote(message, "Amber");
                break;
        }
    }
}
