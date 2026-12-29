using System.Globalization;
using static RabbidLab.Server.AccountFlags;

namespace RabbidLab.Server;

// writes down what we changed, so it can be undone
public sealed partial class DirectoryTools
{
    private sealed record FlagChange(string Label, int Bit, int Before, int After);

    private static ChangedObject ToChanged(LdapRow row, string kind) => new(
        row.Dn,
        row.Bytes("objectGUID") is { Length: 16 } id ? new Guid(id).ToString() : null,
        row.Text("displayName") ?? row.Text("cn") ?? Ldap.Name(row.Dn),
        kind);

    private static void Note(LdapRow row, string kind, params ChangeStep[] steps) => Note(ToChanged(row, kind), steps);

    private static void Note(ChangedObject changed, params ChangeStep[] steps)
    {
        if (ChangeNote.Current is not { } note || steps.Length == 0)
        {
            return;
        }

        note.On(changed);
        foreach (var step in steps)
        {
            note.Step(step);
        }
    }

    private static void NoteNoUndo(ChangedObject changed, string reason, params ChangeStep[] steps)
    {
        ChangeNote.Current?.Cannot(reason);
        Note(changed, steps);
    }

    private static void NoteCreate(LdapRow row, string kind, ChangeStep step) =>
        NoteNoUndo(ToChanged(row, kind), $"Undoing a create would delete the {kind}. Delete the {kind} instead.", step);

    private static void NoteBit(LdapRow row, string kind, FlagChange change)
    {
        var wasOn = (change.Before & change.Bit) != 0;
        var isOn = (change.After & change.Bit) != 0;
        if (wasOn == isOn)
        {
            return;
        }

        string Describe(bool isSet)
        {
            if (change.Bit == Disabled)
            {
                return isSet ? "Disabled" : "Enabled";
            }

            return YesNo(isSet);
        }

        var undo = new StepUndo("bit", "userAccountControl", Bit: change.Bit, On: wasOn);
        Note(row, kind, new ChangeStep(change.Label, [Describe(wasOn)], [Describe(isOn)], undo));
    }

    private static void NoteOption(LdapRow row, string option, bool before, bool after)
    {
        if (before != after)
        {
            var name = AccountOptions.Get(option).Name;
            Note(row, "user", new ChangeStep(name, [YesNo(before)], [YesNo(after)], new StepUndo(option, On: before)));
        }
    }

    private static void NoteGroups(LdapRow row, string kind, List<string> added, List<string> removed)
    {
        if (added.Count + removed.Count == 0)
        {
            return;
        }

        var (before, after) = CompareNames([.. row.Texts("memberOf")], added, removed, "groups");
        Note(row, kind, new ChangeStep("Member of", before, after, new StepUndo("groups", Add: removed, Remove: added)));
    }

    private static void NoteMembers(LdapRow group, List<string> added, List<string> removed)
    {
        if (added.Count + removed.Count == 0)
        {
            return;
        }

        var (before, after) = CompareNames([.. group.TextsInRanges("member")], added, removed, "members");
        Note(group, "group", new ChangeStep("Members", before, after, new StepUndo("members", Add: removed, Remove: added)));
    }

    private static void NoteMove(AdSession ad, LdapRow row, string kind, string newDn)
    {
        var parent = Ldap.Parent(row.Dn);
        var undo = new StepUndo("place", Rdn: Ldap.Split(row.Dn)[0], Parent: parent, Now: [newDn]);
        Note(row, kind, new ChangeStep("Organizational unit", [ad.PlaceName(parent)], [ad.PlaceName(Ldap.Parent(newDn))], undo));
        ChangeNote.Current?.At(newDn);
    }

    // before the delete, there's nothing left to read after it
    private static async Task NoteDelete(AdSession ad, LdapRow row, string kind)
    {
        if (ChangeNote.Current is null)
        {
            return;
        }

        var config = await ad.Connection.ReadConfigDn(ad.Stop) ?? "";
        var (hasRecycleBin, _, _) = await ReadRecycleSettings(ad.Connection, config, ad.Stop);
        var changed = ToChanged(row, kind);
        var parent = Ldap.Parent(row.Dn);
        var place = ad.PlaceName(parent);
        if (hasRecycleBin && changed.Guid is not null)
        {
            var undo = new StepUndo("restore", Rdn: Ldap.Split(row.Dn)[0], Parent: parent);
            Note(changed, new ChangeStep("Location", [place], ["Recycle Bin"], undo));
            return;
        }

        NoteNoUndo(
            changed,
            $"The AD Recycle Bin is not enabled, so the deleted {kind} cannot be restored.",
            new ChangeStep("Location", [place], ["Deleted permanently"]));
    }

    private static ChangeStep SetStep(string label, string attribute, List<string> before, List<string> after) => new(
        label,
        [.. before.Select(value => ShowValue(attribute, value))],
        [.. after.Select(value => ShowValue(attribute, value))],
        new StepUndo("set", attribute, Was: before, Now: after));

    private static string ShowValue(string attribute, string value) => attribute.ToLowerInvariant() switch
    {
        "manager" or "managedby" => Ldap.Name(value),
        "accountexpires" => ShowExpiry(value),
        _ => value,
    };

    private static string ShowExpiry(string value)
    {
        if (IsNever(value))
        {
            return "Never";
        }

        if (!long.TryParse(value, out var fileTime) || ReadFileTime(fileTime) is not { } utc)
        {
            return value;
        }

        // midnight is the end of the day before
        var time = utc.ToLocalTime();
        return time.TimeOfDay == TimeSpan.Zero
            ? $"End of {time.AddDays(-1):yyyy-MM-dd}"
            : time.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
    }

    private static bool IsNever(string? accountExpires) => accountExpires is null or "" or "0" or "9223372036854775807";

    private static bool IsSame(string attribute, IReadOnlyCollection<string> values, IReadOnlyCollection<string> others)
    {
        if (attribute.Equals("accountExpires", StringComparison.OrdinalIgnoreCase))
        {
            var value = values.FirstOrDefault();
            var other = others.FirstOrDefault();
            return value == other || (IsNever(value) && IsNever(other));
        }

        return values.Count == others.Count && values.All(value => others.Contains(value, StringComparer.OrdinalIgnoreCase));
    }

    // a long list only shows what changed, and how many it left alone
    private static (List<string> Before, List<string> After) CompareNames(
        List<string> dns,
        List<string> added,
        List<string> removed,
        string noun)
    {
        var ignoreCase = StringComparer.OrdinalIgnoreCase;
        var before = dns.Distinct(ignoreCase).ToList();
        var kept = before.Where(dn => !removed.Contains(dn, ignoreCase)).ToList();
        if (before.Count + added.Count <= 12)
        {
            var after = kept.Concat(added.Where(dn => !before.Contains(dn, ignoreCase)));
            return (SortedNames(before), SortedNames(after));
        }

        List<string> others = kept.Count > 0 ? [$"and {kept.Count} other {noun}"] : [];
        return ([.. SortedNames(removed), .. others], [.. SortedNames(added), .. others]);
    }

    private static List<string> SortedNames(IEnumerable<string> dns) => [.. dns.Select(Ldap.Name).Order(StringComparer.OrdinalIgnoreCase)];

    private static List<string> ToValues(string? value) => string.IsNullOrEmpty(value) ? [] : [value];

    private static string YesNo(bool value) => value ? "Yes" : "No";
}
