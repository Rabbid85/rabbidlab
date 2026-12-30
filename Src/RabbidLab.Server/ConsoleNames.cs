using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using RabbidLab.Setup;

namespace RabbidLab.Server;

/// <summary>extra addresses for the console, with their DNS alias and their certificate</summary>
public sealed class ConsoleNames(
    DataFolder folder,
    IConsoleDns dns,
    INamesCertificate certificate,
    TimeProvider clock,
    IInstallName install) : IDisposable
{
    private const string NoDomain = "This computer is not joined to a domain. Add the name on your DNS server.";
    private const string NoLogin = "Enter the credentials of an account that can manage DNS.";
    private const string NoLoginToRemove = "Enter the credentials of an account that can manage DNS, or keep the alias in DNS.";

    private readonly JsonFile<ConsoleNamesFile> file = folder.Json<ConsoleNamesFile>("console-names.json", JsonStyle.Indented);
    private Timer? daily;

    /// <summary>a name was added or removed</summary>
    public event Action? Changed;

    public IInstallName Install => install;

    /// <summary>null when this computer isn't in one</summary>
    public string? Domain => dns.Domain;

    public IReadOnlyList<ConsoleName> All()
    {
        lock (file.Gate)
        {
            return [.. file.Read().Names];
        }
    }

    public IReadOnlyList<string> Hidden()
    {
        lock (file.Gate)
        {
            return [.. file.Read().Hidden];
        }
    }

    /// <summary>take one of this computer's own addresses off the list, false when there was nothing to take off</summary>
    public bool Hide(string? address)
    {
        var host = DnsPlan.Clean(address);
        if (host.Length == 0)
        {
            return false;
        }

        lock (file.Gate)
        {
            var saved = file.Read();
            if (!saved.Hidden.Contains(host))
            {
                saved.Hidden.Add(host);
                file.Save(saved);
            }

            return true;
        }
    }

    public void ShowHidden()
    {
        lock (file.Gate)
        {
            var saved = file.Read();
            saved.Hidden.Clear();
            file.Save(saved);
        }
    }

    /// <summary>letters, digits and hyphens between the dots</summary>
    public static bool IsDnsName(string name)
    {
        static bool IsLabel(string label) =>
            label.Length is > 0 and <= 63
            && label.All(c => char.IsAsciiLetterOrDigit(c) || c == '-')
            && label[0] != '-'
            && label[^1] != '-';

        return name.Length is > 0 and <= 253 && name.Split('.').All(IsLabel);
    }

    /// <summary>this computer's IPv4 addresses, the same ones Setup lists</summary>
    public static List<string> Ips()
    {
        try
        {
            var cards = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback);
            var addresses = cards
                .SelectMany(n => n.GetIPProperties().UnicastAddresses)
                .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork)
                .Select(a => a.Address.ToString());
            return [.. addresses.Where(a => !a.StartsWith("169.254.", StringComparison.Ordinal)).Distinct()];
        }
        catch (NetworkInformationException)
        {
            return [];
        }
    }

    /// <summary>DC01 for dc01.contoso.com</summary>
    internal static string ShortServer(string server) => server.Split('.')[0].ToUpperInvariant();

    /// <summary>lab in the domain contoso.com is lab.contoso.com, one with dots stays as typed</summary>
    public string Full(string name) => name.Contains('.') || dns.Domain is null ? name : $"{name}.{dns.Domain}";

    /// <summary>while a name is typed: its full name, whether it can be added and where it goes now</summary>
    public object Look(string? typed)
    {
        var name = DnsPlan.Clean(typed);
        var full = name.Length == 0 ? "" : Full(name);
        if (Problem(name) is { } problem)
        {
            return new { full, problem };
        }

        var (leads, where) = dns.Lookup(full);
        return new { full, leads = leads.ToString().ToLowerInvariant(), where };
    }

    /// <summary>whether its alias can be added, in a sentence</summary>
    public (bool Ok, string Message) Check(NameForm form)
    {
        var name = DnsPlan.Clean(form.Name);
        if (Problem(name) is { } problem)
        {
            return (false, problem);
        }

        if (dns.Domain is null)
        {
            return (false, NoDomain);
        }

        if (Login(form) is not { } login)
        {
            return (false, NoLogin);
        }

        try
        {
            var verdict = DnsPlan.Decide(dns.Read(Full(name), login), out _, out var message);
            return (verdict is DnsVerdict.CanAdd or DnsVerdict.AlreadyHere, InOurName(message));
        }
        catch (DnsProblem e)
        {
            return (false, e.Message);
        }
    }

    /// <summary>the alias if asked for, then the certificate, then a look whether the name works</summary>
    public (NameChange? Change, string? Problem) Add(NameForm form, string by)
    {
        var name = DnsPlan.Clean(form.Name);
        if (Problem(name) is { } problem)
        {
            return (null, problem);
        }

        var added = new ConsoleName { Name = name, Full = Full(name), Added = clock.GetUtcNow().UtcDateTime, AddedBy = by };
        var steps = new List<NameStep>();
        if (form.Dns && AddAlias(added, form, steps) is { } dnsProblem)
        {
            return (null, dnsProblem);
        }

        List<string> names;
        lock (file.Gate)
        {
            // DNS takes a while, somebody else could have added it by now
            var saved = file.Read();
            if (IsListed(saved, added))
            {
                return (null, $"{name} is already in the list.");
            }

            saved.Names.Add(added);
            file.Save(saved);
            names = NamesToCover(saved);
        }

        Changed?.Invoke();
        steps.AddRange(MakeCertificate(names));
        steps.Add(WhereItGoes(added.Full, form.Dns));
        return (new NameChange(added.Full, steps), null);
    }

    /// <summary>the alias only goes when we added it, then the certificate is made again without the name</summary>
    public (NameChange? Change, string? Problem) Remove(NameForm form)
    {
        var name = DnsPlan.Clean(form.Name);
        ConsoleName? removed;
        lock (file.Gate)
        {
            removed = file.Read().Names.Find(n => n.Name == name);
        }

        if (removed is null)
        {
            return name.Length > 0 && install.Name() == name ? RemoveSetupName(form, name) : (null, "The console address no longer exists.");
        }

        var steps = new List<NameStep>();
        if (removed.Alias() is { } alias && RemoveAlias(alias, form, steps) is { } problem)
        {
            return (null, problem);
        }

        List<string> names;
        lock (file.Gate)
        {
            var saved = file.Read();
            saved.Names.RemoveAll(n => n.Name == name);
            file.Save(saved);
            names = NamesToCover(saved);
        }

        Changed?.Invoke();
        var hasCertificate = certificate.Now.Signed is not null || certificate.Now.Local is not null;
        if (certificate.Https && (hasCertificate || names.Count > 0))
        {
            steps.AddRange(MakeCertificate(names));
        }

        return (new NameChange(removed.Full, steps), null);
    }

    /// <summary>now and once a day, the certificates are made again when they're missing or about to expire</summary>
    public void RenewDaily(ILogger log)
    {
        Renew(log);
        daily ??= new Timer(_ => Renew(log), null, TimeSpan.FromDays(1), TimeSpan.FromDays(1));
    }

    public void Dispose() => daily?.Dispose();

    // the name Setup was given isn't in our file, so it's forgotten where Setup keeps it
    private (NameChange? Change, string? Problem) RemoveSetupName(NameForm form, string name)
    {
        var steps = new List<NameStep>();
        var alias = install.Alias();
        if (alias is not null)
        {
            if (RemoveAlias(alias, form, steps) is { } problem)
            {
                return (null, problem);
            }

            if (form.Dns)
            {
                install.ForgetAlias();
            }
        }

        install.Forget();
        steps.Add(new(true, "Removed from this console", "The certificate from Setup still includes this name. This is harmless."));
        Changed?.Invoke();
        return (new NameChange(alias?.Name ?? Full(name), steps), null);
    }

    private string? Problem(string name)
    {
        if (!IsDnsName(name))
        {
            return "Enter a name that uses only letters, numbers and hyphens, such as lab or monitor.";
        }

        var full = Full(name);
        string[] ownNames = [Environment.MachineName, dns.Target, "localhost", install.Name() ?? ""];
        if (ownNames.Contains(name, StringComparer.OrdinalIgnoreCase) || ownNames.Contains(full, StringComparer.OrdinalIgnoreCase))
        {
            return "This is one of this computer's own names and is already in the list.";
        }

        lock (file.Gate)
        {
            return IsListed(file.Read(), new ConsoleName { Name = name, Full = full }) ? $"{name} is already in the list." : null;
        }
    }

    private static bool IsListed(ConsoleNamesFile saved, ConsoleName wanted) =>
        saved.Names.Any(n => n.Name == wanted.Name || n.Full == wanted.Full || n.Full == wanted.Name);

    private string? AddAlias(ConsoleName added, NameForm form, List<NameStep> steps)
    {
        if (dns.Domain is null)
        {
            return NoDomain;
        }

        if (Login(form) is not { } login)
        {
            return NoLogin;
        }

        try
        {
            var facts = dns.Read(added.Full, login);
            var verdict = DnsPlan.Decide(facts, out var zone, out var message);
            if (verdict == DnsVerdict.AlreadyHere)
            {
                steps.Add(new(true, "Already in DNS", InOurName(message)));
                return null;
            }

            if (verdict != DnsVerdict.CanAdd)
            {
                return InOurName(message);
            }

            dns.Add(facts, zone, login);
            added.Zone = zone;
            added.Server = facts.Server;
            added.Target = facts.Target;
            var where = $"{added.Full} → {facts.Target}, in the {zone} zone on {ShortServer(facts.Server)}";
            steps.Add(new(true, "Alias added in DNS", where));
            return null;
        }
        catch (DnsProblem e)
        {
            return e.Message;
        }
    }

    private string? RemoveAlias(DnsAlias alias, NameForm form, List<NameStep> steps)
    {
        if (!form.Dns)
        {
            var where = $"The alias {alias.Name} is still on {ShortServer(alias.Server)}. Remove it there if nothing else uses it.";
            steps.Add(new(false, "Not removed from DNS", where));
            return null;
        }

        if (Login(form) is not { } login)
        {
            return NoLoginToRemove;
        }

        try
        {
            steps.Add(new(true, "Out of DNS", dns.Remove(alias, login)));
            return null;
        }
        catch (DnsProblem e)
        {
            return e.Message;
        }
    }

    // DnsPlan is Setup's and talks about Setup
    private static string InOurName(string message) =>
        message.Replace("Setup does not modify", $"{Product.Title} doesn't change").Replace("Setup", Product.Title);

    private static DnsLogin? Login(NameForm form)
    {
        var isEmpty = string.IsNullOrWhiteSpace(form.Username) || string.IsNullOrEmpty(form.Password);
        return isEmpty ? null : new DnsLogin(form.Username!.Trim(), form.Password!);
    }

    private NameStep WhereItGoes(string full, bool hasAlias)
    {
        var (leads, where) = dns.Lookup(full);
        if (leads == NameLeads.Here)
        {
            return new(true, $"{full} resolves", "It resolves to this computer.");
        }

        if (leads == NameLeads.Elsewhere)
        {
            return new(
                false,
                $"{full} resolves to another address",
                $"From this computer it resolves to {where}. Check the record on your DNS server.");
        }

        return new(false, $"{full} does not resolve yet", hasAlias
            ? "The alias replicates to the other domain controllers within a few minutes. This computer checks again after that."
            : "Add a record on your DNS server, such as your router or Pi-hole. Use Check now on this page to verify it.");
    }

    private static List<string> NamesToCover(ConsoleNamesFile saved) =>
        [.. saved.Names.SelectMany(n => new[] { n.Name, n.Full }).Distinct(StringComparer.OrdinalIgnoreCase)];

    private List<NameStep> MakeCertificate(List<string> names)
    {
        if (!certificate.Https)
        {
            return [new(true, "No certificate needed", "The console is served over HTTP.")];
        }

        try
        {
            return StepsFor(certificate.Make(names));
        }
        catch (Exception e) when (e is CryptographicException or UnauthorizedAccessException or IOException)
        {
            var why = e.Message.Trim().TrimEnd('.');
            return
            [
                new(
                    false,
                    "Certificate not created",
                    $"The certificate could not be created ({why}). Browsers show a certificate warning for this name."),
            ];
        }
    }

    private static List<NameStep> StepsFor(NamesCertificates made)
    {
        var steps = new List<NameStep>();
        if (made.Signed is not null)
        {
            var names = string.Join(", ", made.SignedNames);
            steps.Add(new(
                true,
                "Certificate signed",
                $"Issued for {names} by this console's certificate authority. "
                    + "Computers that trust this authority open the console without a certificate warning."));
        }

        if (made.Local is not null)
        {
            var title = made.Signed is null ? "Certificate created" : "Certificate for the short name";
            steps.Add(new(true, title, $"For {string.Join(", ", made.LocalNames)} · self-signed, trusted on this computer."));
        }

        if (steps.Count == 0)
        {
            steps.Add(new(true, "Certificate removed", "No added names remain, so their certificate was removed."));
        }

        return steps;
    }

    private void Renew(ILogger log)
    {
        try
        {
            List<string> names;
            lock (file.Gate)
            {
                names = NamesToCover(file.Read());
            }

            if (certificate.Https && !certificate.Good(names))
            {
                certificate.Make(names);
                log.LogInformation("Made the certificates for the console addresses again ({Names})", string.Join(", ", names));
            }
        }
        catch (Exception e)
        {
            // the names get the console's own certificate until it works, no reason to stop the start
            log.LogWarning(e, "The certificates for the console addresses could not be made again");
        }
    }
}
