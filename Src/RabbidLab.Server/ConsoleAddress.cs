using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;

namespace RabbidLab.Server;

/// <summary>Settings, Console address: where the console answers, its certificates, the port and the firewall</summary>
public static class ConsoleAddress
{
    /// <summary>Name is what to send to remove it. Hide is set for this computer's own ones, they only leave the list</summary>
    public sealed record Address(string Url, string What, string? Name = null, string? Dns = null, string? Hide = null);

    public sealed record CertificateInfo(string Subject, string Issuer, bool SelfSigned, DateTime Expires, string Fingerprint);

    /// <summary>the CA for added addresses, File is what it downloads as</summary>
    public sealed record AuthorityInfo(string Subject, DateTime Expires, IReadOnlyList<string> LimitedTo, string File);

    public sealed record NamesInfo(DateTime Expires, IReadOnlyList<string> Names);

    /// <summary>Installed means Setup put it there, so running Setup again changes it. Firewall is null when Setup didn't say</summary>
    public sealed record Report(
        string Scheme,
        int Port,
        List<Address> Addresses,
        CertificateInfo? Certificate,
        int? RedirectPort,
        bool RedirectTaken,
        bool? Firewall,
        bool Installed,
        bool Docker,
        bool CanAdd,
        string? Domain,
        AuthorityInfo? Authority,
        NamesInfo? Signed,
        NamesInfo? Local,
        IReadOnlyList<RedirectByName.Claim>? RedirectNames,
        List<Address> Hidden,
        ConsoleAlso.Plan Also);

    private sealed record Ports(Redirect.Plan? Redirect, RedirectByName? ByName, ConsoleAlso.Plan Also);

    private static string AuthorityFile => $"{Product.Name} certificate authority.cer";

    public static void MapConsoleAddressApi(this WebApplication app, Redirect.Plan? redirect, ConsoleAlso.Plan also)
    {
        var ports = new Ports(redirect, app.Services.GetService<RedirectByName>(), also);
        app.MapGet("/api/console", (IServer server, IConfiguration config, ConsoleNames names, INamesCertificate certificates) =>
            Describe(OwnUrl(server, ports), config, names, certificates, ports));
        app.MapGet("/api/console/certificate", Download);
    }

    /// <summary>null when it isn't an address. * and + mean every address, Uri wants a real host there</summary>
    public static Uri? ParseUrl(string? url)
    {
        var withHost = (url ?? "").Replace("://*", "://localhost").Replace("://+", "://localhost");
        return Uri.TryCreate(withHost, UriKind.Absolute, out var parsed) ? parsed : null;
    }

    private static IResult Download(IConfiguration config, INamesCertificate certificates, bool? names, bool? authority)
    {
        var name = $"{Product.Name}.cer";
        X509Certificate2? cert;
        if (authority == true)
        {
            cert = certificates.Now.Authority;
            name = AuthorityFile;
        }
        else
        {
            cert = names == true ? certificates.Now.Local : ClientFiles.Certificate(config);
        }

        return cert is null
            ? Results.NotFound(new { error = "This console does not have that certificate." })
            : Results.File(cert.RawData, "application/pkix-cert", name);
    }

    // not port 80's redirect and not port 443 when it's extra
    private static Uri? OwnUrl(IServer server, Ports ports)
    {
        var addresses = server.Features.Get<IServerAddressesFeature>()?.Addresses ?? [];
        return addresses
            .Select(ParseUrl)
            .FirstOrDefault(u => u is not null
                && u.Port != ports.Redirect?.Port
                && !(ports.Also.Listening && u.Port == ConsoleAlso.Port));
    }

    private static Report Describe(Uri? own, IConfiguration config, ConsoleNames names, INamesCertificate certificates, Ports ports)
    {
        var scheme = own?.Scheme ?? "http";
        var port = own?.Port ?? Product.DefaultPort;
        var isHttps = scheme == "https";
        var forNames = isHttps ? certificates.Now : NamesCertificates.None;

        // in Docker they'd be the container's, no use to anybody
        var addresses = Product.InContainer ? [] : ListAddresses(names, $"{scheme}://", $":{port}");
        var hiddenHosts = names.Hidden();
        var hidden = addresses.Where(a => a.Hide is not null && hiddenHosts.Contains(a.Hide)).ToList();

        return new Report(
            scheme,
            port,
            [.. addresses.Where(a => !hidden.Contains(a))],
            Describe(isHttps ? ClientFiles.Certificate(config) : null),
            ports.Redirect?.Port,
            ports.Redirect?.Taken == true,
            SetupRegistry.Read("Firewall") is int firewall ? firewall == 1 : null,
            SetupRegistry.Read("Port") is not null,
            Product.InContainer,
            OperatingSystem.IsWindows() && !Product.InContainer,
            names.Domain,
            DescribeAuthority(forNames),
            Describe(forNames.Signed, forNames.SignedNames),
            Describe(forNames.Local, forNames.LocalNames),
            ports.ByName?.Claims,
            hidden,
            ports.Also);
    }

    private static List<Address> ListAddresses(ConsoleNames names, string before, string after)
    {
        var addresses = new List<Address>();
        var domain = Addresses.ComputerDomain();
        string Url(string host) => before + host + after;

        foreach (var added in names.All())
        {
            var dns = added.Server is null ? null : AliasOn(added.Server);
            var what = dns is null ? "Added in Settings" : $"Added in Settings · {dns}";
            addresses.Add(new Address(Url(added.Name), what, added.Name, dns));
            if (added.Full != added.Name)
            {
                var whatFull = added.Zone is null ? "Full name" : $"Full name · in the {added.Zone} zone";
                addresses.Add(new Address(Url(added.Full), whatFull, added.Name, dns));
            }
        }

        if (names.Install.Name() is { Length: > 0 } setupName)
        {
            var dns = names.Install.Alias() is { } alias ? AliasOn(alias.Server) : null;
            addresses.Add(new Address(Url(setupName), dns is null ? "Host name" : $"Host name · {dns}", setupName, dns));
            if (!setupName.Contains('.') && domain.Length > 0)
            {
                addresses.Add(new Address(Url($"{setupName}.{domain}"), "Full host name", setupName, dns));
            }
        }

        var computer = Environment.MachineName.ToLowerInvariant();
        addresses.Add(new Address(Url(computer), "Computer name", Hide: computer));
        if (domain.Length > 0)
        {
            addresses.Add(new Address(Url($"{computer}.{domain}"), "Full computer name", Hide: $"{computer}.{domain}"));
        }

        addresses.AddRange(ConsoleNames.Ips().Select(ip => new Address(Url(ip), "IP address", Hide: ip)));
        return addresses;
    }

    private static string AliasOn(string server) => $"an alias in DNS on {ConsoleNames.ShortServer(server)}, pointing to this computer";

    private static CertificateInfo? Describe(X509Certificate2? cert)
    {
        if (cert is null)
        {
            return null;
        }

        return new CertificateInfo(
            cert.Subject,
            cert.GetNameInfo(X509NameType.SimpleName, forIssuer: true),
            cert.SubjectName.RawData.AsSpan().SequenceEqual(cert.IssuerName.RawData),
            cert.NotAfter.ToUniversalTime(),
            Convert.ToHexString(SHA256.HashData(cert.RawData)));
    }

    private static NamesInfo? Describe(X509Certificate2? cert, IReadOnlyList<string> names) =>
        cert is null ? null : new NamesInfo(cert.NotAfter.ToUniversalTime(), names);

    private static AuthorityInfo? DescribeAuthority(NamesCertificates certificates)
    {
        if (certificates.Authority is not { } authority)
        {
            return null;
        }

        var name = authority.GetNameInfo(X509NameType.SimpleName, forIssuer: false);
        return new AuthorityInfo(name, authority.NotAfter.ToUniversalTime(), certificates.LimitedTo, AuthorityFile);
    }
}
