using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading.Tasks;

namespace RabbidLab.Client;

/// <summary>one row of a card, a request for help sends them too</summary>
internal sealed class Fact
{
    public Fact(string label, string value, string? note = null)
    {
        Label = label;
        Value = value;
        Note = note;
    }

    public string Label { get; }
    public string Value { get; }
    public string? Note { get; }
}

/// <summary>what the window knows about this computer and its client</summary>
internal sealed class ComputerFacts
{
    public const string Ip = "IP address";
    public const string Domain = "Domain";
    public const string Model = "Make and model";
    public const string Serial = "Serial number";
    public const string Version = "Version";
    public const string LastCheckIn = "Last check-in";

    private string ip = "";
    private string? domain;
    private bool isReadingHardware;
    private bool isHardwareRead;
    private string? maker;
    private string? model;
    private string? serial;

    /// <summary>DOMAIN\name of whoever is looking</summary>
    public static string User { get; } = string.IsNullOrEmpty(Environment.UserDomainName)
        ? Environment.UserName
        : $"{Environment.UserDomainName}\\{Environment.UserName}";

    /// <summary>only changes with a restart</summary>
    public static string Windows { get; } = Machine.Os;

    /// <summary>asks Windows for what the status doesn't have, changed runs when it's in</summary>
    public async Task Read(Status status, Action changed)
    {
        ip = ReadIp();
        var hardware = ReadHardware(status, changed);
        if (domain is null)
        {
            domain = "";
            domain = await Task.Run(Inventory.Domain) ?? "Not joined to a domain";
            changed();
        }

        await hardware;
    }

    public List<Fact> OfComputer(Status status)
    {
        var made = maker;
        var name = model;
        var number = serial;
        if (status.Model is not null || !isHardwareRead)
        {
            made = status.Maker;
            name = status.Model;
            number = status.Serial;
        }

        // read, but the maker never filled it in
        var none = isHardwareRead || status.Model is not null ? "Not available" : "Not read yet";
        return new List<Fact>
        {
            new("Computer name", Environment.MachineName),
            new("Signed-in user", User),
            new(Ip, ip),
            new(Domain, string.IsNullOrEmpty(domain) ? "Not read yet" : domain!),
            new(Model, NameOf(made, name) ?? none),
            new(Serial, string.IsNullOrEmpty(number) ? none : number!),
            new("Windows", Windows),
        };
    }

    public static List<Fact> OfClient(Status status)
    {
        var isCurrent = status.State == Status.Connected && status.ServerVersion == Agent.Version;
        var checkedIn = status.State == Status.Waiting ? "Waiting for approval" : DateOf(status.CheckedIn, "Never");
        var facts = new List<Fact>
        {
            new(Version, Agent.Version, isCurrent ? "Up to date" : null),
            new("Client ID", string.IsNullOrEmpty(status.Id) ? "None yet" : status.Id!),
            new("Installed", DateOf(status.Installed, "Not available")),
            new("Last update", DateOf(status.Updated, "Not updated yet")),
            new("Service started", DateOf(status.ServiceStarted, "Not running")),
            new(LastCheckIn, checkedIn),
        };
        if (status.Server is { Length: > 0 } server)
        {
            facts.Add(new Fact("Server", server));
        }

        return facts;
    }

    private async Task ReadHardware(Status status, Action changed)
    {
        if (status.Model is not null || isHardwareRead || isReadingHardware)
        {
            return;
        }

        isReadingHardware = true;
        (maker, model, serial) = await Task.Run(Inventory.Hardware);
        isReadingHardware = false;
        isHardwareRead = true;
        changed();
    }

    // the address of the network card with a gateway, when there is one
    private static string ReadIp()
    {
        try
        {
            var address = NetworkInterface.GetAllNetworkInterfaces()
                .Where(IsConnected)
                .Select(card => card.GetIPProperties())
                .OrderByDescending(card => card.GatewayAddresses.Count > 0)
                .SelectMany(card => card.UnicastAddresses)
                .FirstOrDefault(one => one.Address.AddressFamily == AddressFamily.InterNetwork);
            return address?.Address.ToString() ?? "None";
        }
        catch (NetworkInformationException)
        {
            return "Unknown";
        }
    }

    private static bool IsConnected(NetworkInterface card) =>
        card.OperationalStatus == OperationalStatus.Up
        && card.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel);

    private static string? NameOf(string? maker, string? model)
    {
        if (string.IsNullOrEmpty(maker))
        {
            return model;
        }
        if (model is null)
        {
            return ShortMaker(maker!);
        }

        return model.StartsWith(maker!, StringComparison.OrdinalIgnoreCase) ? model : $"{ShortMaker(maker!)} {model}";
    }

    // Dell Inc. is just Dell
    private static string ShortMaker(string maker) =>
        maker.Replace(" Inc.", "").Replace(", Inc.", "").Replace(" Corporation", "").Trim();

    private static string DateOf(DateTime? utc, string none)
    {
        if (utc is null)
        {
            return none;
        }

        var time = utc.Value.ToLocalTime();
        return time.Date == DateTime.Today
            ? $"Today, {time:h:mm tt}"
            : time.ToString("MMM d, yyyy, h:mm tt", CultureInfo.CurrentCulture);
    }
}
