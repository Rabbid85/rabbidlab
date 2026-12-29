using static RabbidLab.Server.AccountFlags;
using static RabbidLab.Server.DomainFilters;

namespace RabbidLab.Server;

public sealed partial class DirectoryTools : IDirectoryActions
{
    // a null value means it wasn't on the form
    private sealed record EditField(
        string Attribute,
        string Label,
        int MaxLength,
        string? Value,
        bool HasLines = false);

    private sealed record FieldEdits(List<LdapMod> Changes, List<string> Labels, List<ChangeStep> Steps);

    public async Task<List<AdMember>> Find(string? search, CancellationToken stop)
    {
        var match = MatchFilter(search, "cn", "sAMAccountName", "displayName");
        if (match.Length == 0)
        {
            return [];
        }

        using var ad = await OpenSession(stop);
        var filter = $"(&(|(&{People})(objectCategory=group)(objectCategory=computer)){match})";
        var (rows, _) = await Search(ad, new AdQuery(ad.BaseDn, filter, MemberAttributes, 40));
        return ToMembers(rows, ad.BaseDn);
    }

    public async Task<List<string>> Edit(string username, UserEdit form, CancellationToken stop)
    {
        using var ad = await OpenSession(stop);
        var user = await FindChangeableUser(ad, username);
        var edits = CompareFields(
            user,
            [
                new("givenName", "first name", 64, form.First),
                new("sn", "last name", 64, form.Last),
                new("displayName", "display name", 256, form.Display),
                new("description", "description", 1024, form.Description),
                new("physicalDeliveryOfficeName", "office", 128, form.Office),
                new("telephoneNumber", "phone", 64, form.Phone),
                new("mail", "email", 256, form.Email),
                new("title", "job title", 128, form.Title),
                new("department", "department", 64, form.Department),
                new("company", "company", 64, form.Company),
                new("manager", "manager", 1024, await FindManager(ad, form.Manager)),
            ]);
        if (edits.Changes.Count == 0)
        {
            return [];
        }

        await Modify(ad, user.Dn, [.. edits.Changes]);
        var changed = ToChanged(user, "user");
        if (edits.Labels.Contains("display name") && PlainText.Trimmed(form.Display) is { } name)
        {
            changed = changed with { Name = name };
        }

        Note(changed, [.. edits.Steps]);
        return edits.Labels;
    }

    public async Task<List<string>> EditObject(ObjectEdit form, CancellationToken stop)
    {
        using var ad = await OpenSession(stop);
        var (row, kind) = await FindChangeableObject(ad, form.Dn ?? "");
        var description = new EditField("description", "description", 1024, form.Description, HasLines: true);
        EditField[] fields = kind switch
        {
            "group" =>
            [
                description,
                new("mail", "email", 256, form.Email, HasLines: true),
                new("info", "notes", 1024, form.Notes?.ReplaceLineEndings("\r\n"), HasLines: true),
            ],
            "computer" =>
            [
                description,
                new("location", "location", 1024, form.Location, HasLines: true),
            ],
            _ => throw new ToolProblem("Edit users from the Users page."),
        };

        var edits = CompareFields(row, fields);
        if (edits.Changes.Count > 0)
        {
            await Modify(ad, row.Dn, [.. edits.Changes]);
            Note(row, kind, [.. edits.Steps]);
        }

        return edits.Labels;
    }

    public async Task SetFlag(string username, string flag, bool on, CancellationToken stop)
    {
        var option = AccountOptions.Get(flag);
        using var ad = await OpenSession(stop);
        var user = await FindUserToSwitch(ad, username);
        switch (option.Id)
        {
            case AccountOptions.MustChange:
                await SetMustChange(ad, user, on);
                break;
            case AccountOptions.CannotChange:
                await SetCannotChange(ad, user, on);
                break;
            default:
                await SetOption(ad, user, option, on);
                break;
        }
    }

    public async Task SetExpiry(string username, DateOnly? last, CancellationToken stop)
    {
        using var ad = await OpenSession(stop);
        var user = await FindUserToSwitch(ad, username);

        // midnight after the last day, same as End of in ADUC
        var after = last is { } day ? ToText(day.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Local).ToFileTimeUtc()) : "0";
        var before = user.Text("accountExpires") ?? "0";
        await Modify(ad, user.Dn, new LdapMod(LdapChange.Replace, "accountExpires", after));
        if (!IsSame("accountExpires", [before], [after]))
        {
            Note(user, "user", SetStep("Account expires", "accountExpires", [before], [after]));
        }
    }

    public async Task Rename(string username, string name, CancellationToken stop)
    {
        var newName = PlainText.Trimmed(name) ?? throw new ToolProblem("Enter the new name.");
        if (newName.Length > 64)
        {
            throw new ToolProblem("Names can be up to 64 characters.");
        }

        using var ad = await OpenSession(stop);
        var user = await FindChangeableUser(ad, username);
        var oldName = Ldap.Name(user.Dn);
        var parent = Ldap.Parent(user.Dn);
        var rdn = $"CN={Ldap.Escape(newName)}";
        var newDn = $"{rdn},{parent}";
        var steps = new List<ChangeStep>();
        if (oldName != newName)
        {
            await MoveTo(ad, user.Dn, rdn, parent);
            var undo = new StepUndo("place", Rdn: Ldap.Split(user.Dn)[0], Parent: parent, Now: [newDn]);
            steps.Add(new ChangeStep("Name", [oldName], [newName], undo));
        }

        // ADUC renames the display name along with it
        await Modify(ad, newDn, new LdapMod(LdapChange.Replace, "displayName", newName));
        if (user.Text("displayName") != newName)
        {
            steps.Add(SetStep("Display name", "displayName", ToValues(user.Text("displayName")), [newName]));
        }

        Note(ToChanged(user, "user") with { Dn = newDn, Name = newName }, [.. steps]);
    }

    public async Task<string> Move(string username, string ou, CancellationToken stop)
    {
        CheckPicked(ou);
        using var ad = await OpenSession(stop);
        return await MoveRow(ad, await FindChangeableUser(ad, username), "user", ou);
    }

    public async Task<string> MoveObject(string dn, string ou, CancellationToken stop)
    {
        CheckPicked(ou);
        using var ad = await OpenSession(stop);
        var (row, kind) = await FindChangeableObject(ad, dn);
        return IsDomainController(row)
            ? throw new ToolProblem($"{Ldap.Name(row.Dn)} is a domain controller. Domain controllers must stay in the Domain Controllers OU.")
            : await MoveRow(ad, row, kind, ou);
    }

    public async Task<string?> ChangeMemberOf(string dn, IReadOnlyList<string> add, IReadOnlyList<string> remove, CancellationToken stop)
    {
        using var ad = await OpenSession(stop);
        var (row, kind) = await FindChangeableObject(ad, dn);

        // a group can't go into itself
        var others = add.Where(group => !string.Equals(group?.Trim(), row.Dn, StringComparison.OrdinalIgnoreCase));
        return await ChangeGroupsOf(ad, row, kind, others, remove);
    }

    private static void CheckPicked(string ou)
    {
        if (string.IsNullOrWhiteSpace(ou))
        {
            throw new ToolProblem("Select a destination OU.");
        }
    }

    private static async Task<string> MoveRow(AdSession ad, LdapRow row, string kind, string ou)
    {
        var place = await FindPlaceForNew(ad, ou, ad.Scope);
        CheckScope(ad, place);

        var parent = Ldap.Parent(row.Dn);
        if (!string.Equals(parent, place, StringComparison.OrdinalIgnoreCase))
        {
            var rdn = Ldap.Split(row.Dn)[0];
            await MoveTo(ad, row.Dn, rdn, place);
            NoteMove(ad, row, kind, $"{rdn},{place}");
        }

        return ad.PlaceName(place);
    }

    private static async Task MoveTo(AdSession ad, string dn, string rdn, string parent)
    {
        try
        {
            await ad.Connection.Rename(dn, rdn, parent, ad.Stop);
        }
        catch (LdapRefused e)
        {
            throw new ToolProblem(e.Code switch
            {
                LdapRefused.EntryExists => $"An object named {Ldap.Name(rdn)} already exists in {ad.PathOf(parent)}.",
                LdapRefused.InsufficientRights => $"Access denied. {ad.Account} does not have permission to move or rename {Ldap.Name(dn)} to that location.",
                _ => Explain(e, ad.Account),
            });
        }
    }

    private static async Task SetOption(AdSession ad, LdapRow user, AccountOption option, bool isOn)
    {
        var before = AccountFlagsOf(user);
        var after = isOn ? before | option.Bit : before & ~option.Bit;
        if (after != before)
        {
            await Modify(ad, user.Dn, SetAccountFlags(after));
            NoteBit(user, "user", new FlagChange(option.Name, option.Bit, before, after));
        }
    }

    private static async Task SetMustChange(AdSession ad, LdapRow user, bool isOn)
    {
        if (isOn && (AccountFlagsOf(user) & DontExpire) != 0)
        {
            throw new ToolProblem($"The password for {UsernameOf(user)} never expires, so a change at next sign-in cannot be required. Set the password to expire per policy first.");
        }

        await Modify(ad, user.Dn, PasswordLastSet(isOn));
        NoteOption(user, AccountOptions.MustChange, user.Number("pwdLastSet") == 0, isOn);
    }

    // 0 means change it now, -1 means it was just set
    private static LdapMod PasswordLastSet(bool mustChange) => new(LdapChange.Replace, "pwdLastSet", mustChange ? "0" : "-1");

    private static async Task SetCannotChange(AdSession ad, LdapRow user, bool isOn)
    {
        var before = await WriteCannotChange(ad, user.Dn, UsernameOf(user), isOn);
        NoteOption(user, AccountOptions.CannotChange, before, isOn);
    }

    // it's a deny in the account's permissions, not a flag, gives back what it was
    private static async Task<bool> WriteCannotChange(AdSession ad, string dn, string name, bool isOn)
    {
        var dacl = await ReadPermissions(ad, dn, name);
        try
        {
            await ad.Connection.WriteDacl(dn, Dacl.SetCannotChangePassword(dacl, isOn), ad.Stop);
            return Dacl.CannotChangePassword(dacl);
        }
        catch (LdapRefused e) when (e.Code == LdapRefused.InsufficientRights)
        {
            throw new ToolProblem($"Access denied. {ad.Account} does not have permission to change the permissions on {name}.");
        }
        catch (LdapRefused e)
        {
            throw new ToolProblem(Explain(e, ad.Account));
        }
        catch (FormatException e)
        {
            throw new ToolProblem($"Could not change the permissions on {name}: {e.Message}");
        }
    }

    private static async Task<byte[]> ReadPermissions(AdSession ad, string dn, string name) =>
        await ad.Connection.ReadDacl(dn, ad.Stop)
        ?? throw new ToolProblem($"Access denied. {ad.Account} cannot read the permissions on {name}.");

    private static async Task<string?> FindManager(AdSession ad, string? dn)
    {
        if (PlainText.Trimmed(dn) is not { } manager)
        {
            return dn;
        }

        var rows = await ad.Connection.Find(CheckDomain(manager, ad.BaseDn), $"(&{People})", false, ["distinguishedName"], 1, ad.Stop);
        return rows.FirstOrDefault()?.Dn ?? throw new ToolProblem("The selected manager no longer exists in Active Directory.");
    }

    private static FieldEdits CompareFields(LdapRow row, IEnumerable<EditField> fields)
    {
        var edits = new FieldEdits([], [], []);
        foreach (var field in fields.Where(field => field.Value is not null))
        {
            var value = field.Value!.Trim();
            if (value.Length > field.MaxLength)
            {
                throw new ToolProblem($"The {field.Label} can be up to {field.MaxLength} characters.");
            }

            if (value.Any(c => char.IsControl(c) && !(field.HasLines && c is '\r' or '\n')))
            {
                throw new ToolProblem($"The {field.Label} contains characters that cannot be stored.");
            }

            var before = row.Text(field.Attribute) ?? "";
            if (before == value)
            {
                continue;
            }

            edits.Changes.Add(value.Length == 0
                ? new LdapMod(LdapChange.Delete, field.Attribute)
                : new LdapMod(LdapChange.Replace, field.Attribute, value));
            edits.Labels.Add(field.Label);
            edits.Steps.Add(SetStep(PlainText.UpperFirst(field.Label), field.Attribute, ToValues(before), ToValues(value)));
        }

        return edits;
    }
}
