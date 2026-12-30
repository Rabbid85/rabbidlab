using RabbidLab.Server;
using RabbidLab.Setup;

namespace RabbidLab.Tests;

public sealed class FakeConsoleDns : IConsoleDns
{
    public string? Domain { get; set; } = "contoso.com";

    public string Target => "server1.contoso.com";

    public Dictionary<string, List<DnsRecordInfo>> Records { get; } = [];

    public List<string> Added { get; } = [];

    public List<string> Removed { get; } = [];

    public List<DnsLogin> Logins { get; } = [];

    public (NameLeads Leads, string Where) Lookup(string name) => Added.Contains(name) ? (NameLeads.Here, Target) : (NameLeads.Nowhere, "");

    public DnsFacts Read(string name, DnsLogin login)
    {
        Logins.Add(login);
        if (login.Password == "wrong")
        {
            throw new DnsProblem("The username or password is wrong.");
        }

        return new DnsFacts
        {
            Name = name,
            Server = "dc01.contoso.com",
            Target = Target,
            Zones = [new() { Name = "contoso.com", Primary = true }],
            Records = Records.GetValueOrDefault(name) ?? [],
            TargetAddresses = ["192.0.2.10"],
            MyAddresses = ["192.0.2.10"],
        };
    }

    public void Add(DnsFacts facts, string zone, DnsLogin login) => Added.Add(facts.Name);

    public string Remove(DnsAlias alias, DnsLogin login)
    {
        Logins.Add(login);
        Removed.Add($"{alias.Name} in {alias.Zone} on {alias.Server} to {alias.Target}");
        Added.Remove(alias.Name);
        return $"Took the alias {alias.Name} out of DNS on {alias.Server}.";
    }
}
