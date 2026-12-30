using System.Text.RegularExpressions;

namespace RabbidLab.Server;

/// <summary>something that happened that an alert can be about</summary>
public sealed record AlertFact(
    string Event,
    string Title,
    string Text,
    string? Subject = null,
    string? SubjectName = null,
    string? Group = null,
    string? What = null,
    string? Computer = null,
    string? Os = null,
    string? Address = null,
    string? Reason = null,
    string? By = null,
    DateTime? At = null,
    string? Flags = null,
    string? Program = null,
    string? Sighting = null);

/// <summary>turns the activity log and the AD audit into facts. Domain sign-ins are in SignInFacts</summary>
public static class AlertFacts
{
    /// <summary>null when no alert is about it</summary>
    public static AlertFact? FromActivity(ActivityEntry entry)
    {
        var title = entry.Title;
        var detail = entry.Detail ?? "";
        var by = $"By {PersonName.Shown(entry.By)}.";
        var from = entry.From ?? "an unknown address";
        var fact = new AlertFact("", title, by, Address: entry.From, By: entry.By, At: entry.At);

        switch (entry.Action)
        {
            // names nobody has are just noise
            case "signin.failed" when entry.By != SignIn.Unknown:
                return fact with
                {
                    Event = "signin.fail",
                    Title = $"{entry.By} failed to sign in to {Product.Title}",
                    Text = $"From {from}.",
                    Subject = entry.By,
                };
            case "signin.locked" when entry.By != SignIn.Unknown:
                return fact with
                {
                    Event = "signin.lock",
                    Title = $"{entry.By} is locked out of {Product.Title}",
                    Text = $"Too many failed sign-ins, the last from {from}. Unlock it in Settings, Sign-in.",
                    Subject = entry.By,
                };

            case "ad.password":
                return fact with { Event = "ad.password", Subject = Find(title, @" for (\S+)") };

            case "role.add" or "role.change" or "role.delete" or "role.member.add" or "role.member.remove":
                return fact with { Event = "rl.role" };

            case "settings.idle" or "settings.lock" or "update.settings" or "ad.settings" or "client.settings"
                or "ad.domain.set" or "account.add-admin" or "ad.readonly.off":
                return fact with { Event = "rl.settings" };

            case "workflow.failed":
                return fact with { Event = "rl.flow", Text = detail };
            case "ad.workflow.run" or "ad.offboard.stage" when entry.Result is "failed" or "warning":
                return fact with
                {
                    Event = "rl.flow",
                    Title = $"{title} stopped at a failed step",
                    Text = entry.Detail ?? by,
                    Subject = Find(title, @" for (\S+)$"),
                    SubjectName = Find(title, " for (.+)$"),
                };

            case "job.failed":
                return fact with { Event = "rl.job", Text = detail };
            case "ad.service.failed":
                return fact with { Event = "rl.svc", Text = detail };
            case "apps.hand":
                return fact with { Event = "apps.hand", Text = detail };
            case "apps.sync.failed":
                return fact with { Event = "apps.sync", Text = detail };

            case "client.join":
                return fact with
                {
                    Event = "dev.new",
                    Text = entry.From is null ? "" : $"From {entry.From}.",
                    Computer = Find(title, @"^(\S+) connected"),
                };
            case "client.rollback":
                return fact with
                {
                    Event = "dev.rollback",
                    Text = $"The new client did not check in with the server. {detail}".TrimEnd(),
                    Computer = Find(title, @" on (\S+) rolled back"),
                };
            case "client.stopped":
                return fact with { Event = "dev.rollback", Text = detail };
            case "client.uninstall" or "client.remove":
                return fact with { Event = "dev.uninstall" };

            case "network.new":
                return fact with { Event = "net.new", Text = detail, Computer = Find(title, @"^(.+?) \(") };

            case "gpo.change" or "gpo.new" or "gpo.delete" or "gpo.link" or "gpo.rename" or "gpo.restore"
                or "gpo.block" or "gpo.apply" or "gpo.wmifilter" when entry.Result != "failed":
                return fact with { Event = "ad.gpo" };
        }

        if (!IsActionOnComputer(entry))
        {
            return null;
        }
        return fact with
        {
            Event = "rl.action",
            Text = detail.Length > 0 ? $"{by} {detail}" : by,
            Subject = entry.By,
            Computer = Find(title, @" on (\S+?)[.,:]?(?: |$)"),
        };
    }

    /// <summary>service is our own account, so its changes aren't "outside Rabbid Lab"</summary>
    public static List<AlertFact> FromAudit(IReadOnlyList<AuditEntry> entries, string? service)
    {
        var facts = new List<AlertFact>();
        var toldOutside = new HashSet<string>();
        foreach (var entry in entries)
        {
            var account = entry.Account is null ? null : Ldap.Account(entry.Account);
            var isOurs = service is not null && string.Equals(account, service, StringComparison.OrdinalIgnoreCase);
            var who = isOurs ? Product.Title : entry.ByName ?? account ?? "an unknown account";

            facts.AddRange(FromChange(entry, who));
            if (!isOurs && account is not null && toldOutside.Add(entry.Op))
            {
                facts.Add(ChangedOutside(entry, who));
            }
        }
        return facts;
    }

    private static IEnumerable<AlertFact> FromChange(AuditEntry entry, string who)
    {
        var name = Ldap.Name(entry.Dn);
        var fact = new AlertFact(
            "",
            $"The {KindWord(entry.Kind)} {name}",
            $"By {PersonName.Shown(who)}, on {entry.Dc}.",
            SubjectName: name,
            What: entry.Kind,
            By: who,
            At: entry.At);

        if (entry.Kind == "group" && Is(entry.Attribute, "member"))
        {
            var added = entry.New.Select(Ldap.Name).Select(member => fact with
            {
                Event = "ad.group.add",
                Title = $"{member} was added to {name}",
                SubjectName = member,
                Group = name,
            });
            var removed = entry.Old.Select(Ldap.Name).Select(member => fact with
            {
                Event = "ad.group.remove",
                Title = $"{member} was removed from {name}",
                SubjectName = member,
                Group = name,
            });
            return added.Concat(removed);
        }
        if (entry.What == "deleted")
        {
            return [fact with { Event = "ad.delete", Title = $"{fact.Title} was deleted" }];
        }
        if (entry.What == "made")
        {
            return [fact with { Event = "ad.create", Title = $"{fact.Title} was created" }];
        }

        if (Is(entry.Attribute, "userAccountControl")
            && IsDisabled(entry.Old) is { } was
            && IsDisabled(entry.New) is { } isNow
            && was != isNow)
        {
            return [fact with { Event = "ad.disable", Title = $"{fact.Title} was {(isNow ? "disabled" : "enabled")}" }];
        }
        return [];
    }

    private static AlertFact ChangedOutside(AuditEntry entry, string who)
    {
        var name = Ldap.Name(entry.Dn);
        return new(
            "ad.outside",
            $"{who} {entry.What} the {KindWord(entry.Kind)} {name}",
            $"Outside {Product.Title}, on {entry.Dc}.",
            SubjectName: name,
            What: entry.Kind,
            By: who,
            At: entry.At);
    }

    private static string KindWord(string kind) => kind == "ou" ? "OU" : kind;

    // 2 is ACCOUNTDISABLE
    private static bool? IsDisabled(List<string> values) =>
        values.Count > 0 && int.TryParse(values[0], out var flags) ? (flags & 2) != 0 : null;

    private static bool Is(string attribute, string name) => attribute.Equals(name, StringComparison.OrdinalIgnoreCase);

    private static string? Find(string title, string pattern) =>
        Regex.Match(title, pattern) is { Success: true } match ? match.Groups[1].Value : null;

    // done by a person, and it worked
    private static bool IsActionOnComputer(ActivityEntry entry)
    {
        if (entry.Result == "failed" || entry.By == Product.Title || entry.By.StartsWith("The client on ", StringComparison.Ordinal))
        {
            return false;
        }
        return entry.Action.StartsWith("tools.", StringComparison.Ordinal)
            || entry.Action is "job.run" or "job.cancel" or "client.block" or "client.unblock" or "devices.wake" or "devices.wmi";
    }
}
