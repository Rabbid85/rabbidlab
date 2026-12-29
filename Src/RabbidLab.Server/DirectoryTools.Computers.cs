using System.Text.RegularExpressions;
using static RabbidLab.Server.AccountFlags;

namespace RabbidLab.Server;

public sealed partial class DirectoryTools
{
    public async Task<(List<AdComputer> Computers, bool More)> Computers(CancellationToken stop)
    {
        using var ad = await OpenSession(stop);
        var (rows, more) = await Search(ad, new AdQuery(ad.Scope, "(objectCategory=computer)", ComputerAttributes));
        var computers = rows
            .Select(row => ToComputer(ad, row))
            .OrderBy(computer => computer.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        return (computers, more);
    }

    public async Task<AdComputer> CreateComputer(NewAdComputer form, CancellationToken stop)
    {
        var name = form.Name?.Trim().ToUpperInvariant() ?? "";
        if (!ComputerName().IsMatch(name) || name.All(char.IsAsciiDigit))
        {
            throw new ToolProblem("Computer names must be 1 to 15 letters, digits or hyphens, cannot be all digits, and cannot start with a hyphen.");
        }

        using var ad = await OpenSession(stop);
        var ou = await FindPlaceForNew(ad, form.Ou, NewComputersPlace(ad.Setup));
        CheckMayCreateIn(ad, ou, "computers");
        CheckReach(ou);
        if (await IsTaken(ad, name + "$"))
        {
            throw new ToolProblem($"A computer named {name} already exists in {ad.Domain}.");
        }

        var dn = $"CN={Ldap.Escape(name)},{ou}";
        await AddComputer(ad, dn, form.Description);

        var row = await ad.Read(dn, ComputerAttributes) ?? throw new ToolProblem($"{name} was created, but could not be read back.");
        NoteCreate(row, "computer", new ChangeStep("Computer account", ["None"], [$"{name} in {ad.PlaceName(ou)}"]));
        return ToComputer(ad, row);
    }

    public async Task EnableComputer(string name, bool on, CancellationToken stop)
    {
        using var ad = await OpenSession(stop);
        await SwitchAccount(ad, await FindChangeableComputer(ad, name), "computer", on);
    }

    public async Task DeleteComputer(string name, CancellationToken stop)
    {
        using var ad = await OpenSession(stop);
        await DeleteObject(ad, await FindChangeableComputer(ad, name), "computer");
    }

    // no password yet, the computer sets its own when it joins
    private static async Task AddComputer(AdSession ad, string dn, string? description)
    {
        var name = Ldap.Name(dn);
        var attributes = new Dictionary<string, object[]>
        {
            ["objectClass"] = ["computer"],
            ["sAMAccountName"] = [name + "$"],
            ["userAccountControl"] = [ToText(Workstation | PasswordNotRequired)],
        };
        AddFilled(attributes, "description", description);

        try
        {
            await ad.Connection.Add(dn, attributes, ad.Stop);
        }
        catch (LdapRefused e)
        {
            var place = ad.PathOf(Ldap.Parent(dn));
            throw new ToolProblem(e.Code switch
            {
                LdapRefused.EntryExists => $"An object named {name} already exists in {place}.",
                LdapRefused.InsufficientRights => $"Access denied. {ad.Account} does not have permission to create computers in {place}.",
                _ => Explain(e, ad.Account),
            });
        }
    }

    [GeneratedRegex("^[A-Z0-9][A-Z0-9-]{0,14}$")]
    private static partial Regex ComputerName();
}
