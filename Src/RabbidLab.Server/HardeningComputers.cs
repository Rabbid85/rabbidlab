namespace RabbidLab.Server;

/// <summary>Hardening is null until its client sent it once</summary>
public sealed record ClientComputer(string Name, string? Os, DeviceHardening? Hardening);

public interface IHardeningComputers
{
    IReadOnlyList<ClientComputer> List();
}

/// <summary>the computers in Devices, with what came along in their inventory</summary>
public sealed class ClientHardeningComputers(Clients clients, Inventories inventories) : IHardeningComputers
{
    public IReadOnlyList<ClientComputer> List() =>
    [
        .. clients.All()
            .Where(client => client.Approved is not null && !client.Uninstall)
            .Select(client => new ClientComputer(client.Computer, client.Os, inventories.Get(client.Id)?.Hardening)),
    ];
}

/// <summary>turns what a client sent into the same values a DC gets</summary>
public static class ClientHardening
{
    private const string Client = "client";
    private const string Error = "error";

    public static DcReading Read(ClientComputer computer)
    {
        var kind = DcSettings.KindOf(computer.Os);
        var values = computer.Hardening is { } sent ? Values(computer.Name, sent) : NotSent(computer.Name);
        return new DcReading
        {
            Name = computer.Name,
            Kind = kind,
            At = computer.Hardening?.Checked ?? default,
            Values = DcSettingList.OnlyFor(kind, values),
        };
    }

    private static Dictionary<string, DcValue> NotSent(string name) => DcSettingList.AllAs(new DcValue(
        "Not sent yet",
        null,
        $"The client on {name} has not sent its security settings yet. It sends them with its next inventory, once it runs 1.1.360 or later.",
        Client));

    private static Dictionary<string, DcValue> Values(string name, DeviceHardening sent)
    {
        var noSmb = DcValue.Unread($"{name} did not answer an SMB negotiate from its own client.", Error);
        return new Dictionary<string, DcValue>
        {
            ["smb"] = sent.SmbSigning is { } signing ? DcRules.SmbSigning(signing) : noSmb,
            ["smb1"] = sent.Smb1 is { } smb1 ? DcRules.Smb1(smb1) : noSmb,
            ["ntlm"] = DcRules.LmLevel(sent.LmLevel),
            ["tls"] = DcRules.Tls(sent.Tls10, sent.Tls11),
            ["kerb"] = DcRules.Kerberos(sent.Etypes),
            ["lapsm"] = DcRules.MemberLaps(sent.LapsDirectory, sent.LapsLegacy),
            ["llmnr"] = DcRules.Llmnr(sent.Multicast),
        };
    }
}
