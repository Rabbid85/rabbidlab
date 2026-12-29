using System.Globalization;

namespace RabbidLab.Server;

/// <summary>one run of the domain checks, the DomainChecks files fill it in</summary>
internal sealed class DomainReport(AdSession ad, LdapRow domain, LdapRow? root)
{
    private const int FoundListed = 50;

    private readonly List<AdSetting> settings = [];

    public AdSession Ad => ad;

    public LdapRow Domain => domain;

    public LdapRow? Root => root;

    public DateTime Now { get; } = DateTime.UtcNow;

    public string? Config => root?.Text("configurationNamingContext");

    public string? DomainSid { get; } = DirectoryTools.SidText(domain.Bytes("objectSid"));

    public List<AdSetting> Finish() => DomainCatalog.Arrange(settings);

    public void Add(AdSetting setting) => settings.Add(setting);

    /// <summary>for the ones that list what they found, None is always good</summary>
    public void AddFound(DomainCheck check, List<AdMember> found)
    {
        var isClean = found.Count == 0;
        Add(new AdSetting
        {
            Key = check.Key,
            Name = check.Name,
            Now = isClean ? "None" : Count(found.Count, check.One, check.Many),
            Recommended = check.Recommended,
            Tone = isClean ? "good" : check.Tone,
            About = check.About,
            Found = Trim(found),
            Fix = isClean ? null : check.Fix,
            Act = isClean ? null : check.Act,
        });
    }

    /// <summary>one check nobody may read shouldn't take the whole page down</summary>
    public async Task Try(string key, string name, Func<Task> check)
    {
        try
        {
            await check();
        }
        catch (LdapRefused)
        {
            Add(new AdSetting
            {
                Key = key,
                Name = name,
                Now = "Could not be read",
                Tone = "unknown",
                About = $"{ad.Account} does not have permission to read the data this check needs.",
            });
        }
    }

    public async Task<List<AdMember>> Find(string filter)
    {
        var rows = await ad.FindAll(filter, "objectClass", "sAMAccountName", "displayName", "cn");
        return [.. rows.Where(row => !DirectoryTools.IsInDnsPartition(row.Dn)).Select(ToMember)];
    }

    /// <summary>empty when there's no such group</summary>
    public async Task<List<AdMember>> FindMembersOf(LdapRow? group) =>
        group is null ? [] : await Find($"(memberOf={ActiveDirectory.Escape(group.Dn)})");

    /// <summary>by the last part of its SID, the names are different in every language</summary>
    public Task<LdapRow?> FindWellKnown(int rid, params string[] attributes) =>
        ad.FindFirst($"(objectSid={DomainSid}-{rid})", attributes);

    public AdMember ToMember(LdapRow row) => DirectoryTools.ToMember(row, ad.BaseDn);

    public static List<AdMember> Trim(List<AdMember> found) => [.. found.Take(FoundListed)];

    /// <summary>1,000+ when there could be more than AD sent</summary>
    public static string Count(int count, string one, string many)
    {
        var number = count.ToString("N0", CultureInfo.InvariantCulture);
        return count < Ldap.PageSize ? PlainText.Count(count, one, many) : $"{number}+ {many}";
    }

    /// <summary>Never, Today or 12 days ago</summary>
    public static string DescribeDays(int? days) => days switch
    {
        null => "Never",
        0 => "Today",
        _ => $"{PlainText.Count(days.Value, "day", "days")} ago",
    };

    public static string ToFileTime(DateTime time) => time.ToFileTimeUtc().ToString(CultureInfo.InvariantCulture);
}

/// <summary>Tone is for when it found something, Act is the fix the page has a button for</summary>
internal sealed record DomainCheck
{
    public required string Key { get; init; }

    public required string Name { get; init; }

    public string One { get; init; } = "account";

    public string Many { get; init; } = "accounts";

    public required string Recommended { get; init; }

    public required string About { get; init; }

    public required string Fix { get; init; }

    public string? Act { get; init; }

    public string Tone { get; init; } = "bad";
}
