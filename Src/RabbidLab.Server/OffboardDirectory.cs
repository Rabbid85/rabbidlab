using static RabbidLab.Server.DomainFilters;

namespace RabbidLab.Server;

/// <summary>the AD bits offboarding needs that the Users page has no button for</summary>
public interface IOffboardDirectory
{
    /// <summary>no Exchange in the schema, no msExchHideFromAddressLists to set</summary>
    Task<bool> HasExchange(CancellationToken stop);

    /// <summary>false when there's no Exchange in the schema, nothing got changed then</summary>
    Task<bool> HideFromAddressLists(string username, CancellationToken stop);

    /// <summary>clears phone, mobile and office, gives back the names of the ones that had something in them</summary>
    Task<List<string>> ClearContact(string username, CancellationToken stop);

    Task<List<AdMember>> Reports(string dn, CancellationToken stop);

    Task<List<AdMember>> ManagedComputers(string dn, CancellationToken stop);

    /// <summary>looks in the whole domain, not just the scope</summary>
    Task<string?> MailOf(string username, CancellationToken stop);

    Task<string?> MailAt(string dn, CancellationToken stop);
}

public sealed partial class DirectoryTools : IOffboardDirectory
{
    private const string HideAttribute = "msExchHideFromAddressLists";

    public async Task<bool> HasExchange(CancellationToken stop)
    {
        using var ad = await OpenSession(stop);
        return await HasExchange(ad);
    }

    public async Task<bool> HideFromAddressLists(string username, CancellationToken stop)
    {
        using var ad = await OpenSession(stop);
        if (!await HasExchange(ad))
        {
            return false;
        }

        var user = await FindChangeableUser(ad, username);
        var before = (await ad.Read(user.Dn, HideAttribute))?.Text(HideAttribute);
        if (!string.Equals(before, "TRUE", StringComparison.OrdinalIgnoreCase))
        {
            await Modify(ad, user.Dn, new LdapMod(LdapChange.Replace, HideAttribute, "TRUE"));
            Note(user, "user", SetStep("Hide from address lists", HideAttribute, ToValues(before), ["TRUE"]));
        }

        return true;
    }

    public async Task<List<string>> ClearContact(string username, CancellationToken stop)
    {
        using var ad = await OpenSession(stop);
        var user = await FindChangeableUser(ad, username);
        var edits = CompareFields(
            user,
            [
                new("telephoneNumber", "phone", 64, ""),
                new("mobile", "mobile", 64, ""),
                new("physicalDeliveryOfficeName", "office", 128, ""),
            ]);
        if (edits.Changes.Count > 0)
        {
            await Modify(ad, user.Dn, [.. edits.Changes]);
            Note(user, "user", [.. edits.Steps]);
        }

        return edits.Labels;
    }

    public Task<List<AdMember>> Reports(string dn, CancellationToken stop) => FindPointingAt(dn, People, "manager", stop);

    public Task<List<AdMember>> ManagedComputers(string dn, CancellationToken stop) =>
        FindPointingAt(dn, "(objectCategory=computer)", "managedBy", stop);

    public async Task<string?> MailOf(string username, CancellationToken stop)
    {
        using var ad = await OpenSession(stop);
        var filter = $"(&{People}(sAMAccountName={ActiveDirectory.Escape(username.Trim())}))";
        return PlainText.Trimmed((await ad.FindFirst(filter, "mail"))?.Text("mail"));
    }

    public async Task<string?> MailAt(string dn, CancellationToken stop)
    {
        using var ad = await OpenSession(stop);
        return PlainText.Trimmed((await ad.Read(CheckDomain(dn, ad.BaseDn), "mail"))?.Text("mail"));
    }

    // Exchange adds this attribute to the schema when it's installed
    private static async Task<bool> HasExchange(AdSession ad)
    {
        var schema = (await ad.Read("", "schemaNamingContext"))?.Text("schemaNamingContext");
        if (schema is null && await ad.Connection.ReadConfigDn(ad.Stop) is { } config)
        {
            schema = $"CN=Schema,{config}";
        }

        if (schema is null)
        {
            return false;
        }

        return (await ad.Connection.Find(schema, $"(lDAPDisplayName={HideAttribute})", true, ["lDAPDisplayName"], 1, ad.Stop)).Count > 0;
    }

    private async Task<List<AdMember>> FindPointingAt(string dn, string kind, string attribute, CancellationToken stop)
    {
        using var ad = await OpenSession(stop);
        var target = ActiveDirectory.Escape(CheckDomain(dn, ad.BaseDn));
        var (rows, _) = await Search(ad, new AdQuery(ad.Scope, $"(&{kind}({attribute}={target}))", MemberAttributes));
        return [.. rows.Select(row => ToMember(row, ad.BaseDn)).OrderBy(member => member.Name, StringComparer.OrdinalIgnoreCase)];
    }
}
