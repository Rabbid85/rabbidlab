namespace RabbidLab.Server;

/// <summary>the alerts a new server starts with. Yours to change or delete like any other</summary>
public static class AlertPresets
{
    /// <summary>Settings, Active Directory links to this one</summary>
    public const string ServiceAccount = "p-svc";

    /// <summary>and Devices, Watched programs to this one</summary>
    public const string Program = "p-program";

    public static EventRule Get(string id, IReadOnlyCollection<string> to, DateTime now) =>
        All(to, now).Single(rule => rule.Id == id);

    public static List<EventRule> All(IReadOnlyCollection<string> to, DateTime now)
    {
        // one typo isn't an attack
        var failed = New("p-fail", "Too many failed sign-ins", "ad.signin.fail");
        failed.Times = 5;

        var admins = New("p-admins", "Added to a privileged group", "ad.group.add");
        admins.Severity = "critical";
        admins.Conditions = [new() { Field = "group", Op = "oneof", Value = string.Join(", ", AlertEvents.Privileged) }];

        var program = New(Program, "Watched program seen", Watching.Event);
        program.Quiet = true;

        List<EventRule> rules =
        [
            failed,
            New("p-lock", "Account locked out", "ad.lockout"),
            New("p-spray", "Password spraying", "ad.spray"),
            New("p-disabled", "Disabled or expired account", "ad.signin.disabled"),
            New("p-many", "Sign-ins to many computers", "ad.signin.many"),
            New("p-new", "Sign-in to an unusual computer", "ad.signin.new"),
            New("p-hours", "Sign-in outside usual hours", "ad.signin.hours"),
            New("p-delete", "Objects deleted", "ad.delete"),
            admins,
            New(ServiceAccount, "Service account stopped working", "rl.svc"),
            program,
        ];
        foreach (var rule in rules)
        {
            rule.To = [.. to];
            rule.Made = now;
        }
        program.To = [.. to.Append(Channels.Console).Distinct()];
        return rules;
    }

    private static EventRule New(string id, string name, string eventId)
    {
        var about = AlertEvents.Get(eventId)!;
        return new()
        {
            Id = id,
            Name = name,
            Event = eventId,
            Severity = about.Severity,
            Times = about.Times,
            Minutes = about.Minutes,
            Per = about.Per,
            Distinct = about.Distinct,
            From = "builtin",
            By = Product.Title,
        };
    }
}
