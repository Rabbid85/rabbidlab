namespace RabbidLab.Server;

/// <summary>who may see or change what's scheduled for somebody. One per request, it remembers what it looked up</summary>
public sealed class PeopleAccess(HttpContext context)
{
    private readonly Roles roles = context.RequestServices.GetRequiredService<Roles>();
    private readonly Who who = Who.Of(context.User);
    private readonly Dictionary<string, IReadOnlyList<string>?> reaches = [];

    private bool SeesUsers { get; } = Access.Can(context, Permissions.AdView);

    private bool ManagesWorkflows { get; } = Access.Can(context, Permissions.AdWorkflows);

    public bool Sees(PersonPlan plan) => SeesUsers && Covers(Permissions.AdView, plan.Dn);

    /// <summary>whoever scheduled it, whoever manages workflows, and for an offboarding whoever can disable the account</summary>
    public bool CanChange(PersonPlan plan)
    {
        if (!Sees(plan))
        {
            return false;
        }

        return ManagesWorkflows || IsTheirs(plan) || (plan.Leaving && CanDisable(plan));
    }

    /// <summary>no dn means there's no account yet, so no ou decides about it</summary>
    public bool Covers(string permission, string? dn)
    {
        if (dn is null)
        {
            return true;
        }

        if (!reaches.TryGetValue(permission, out var reach))
        {
            reach = roles.Reach(who, permission);
            reaches[permission] = reach;
        }
        return reach is null || reach.Any(ou => Ldap.Under(dn, ou));
    }

    private bool IsTheirs(PersonPlan plan) =>
        who.Source == plan.By.Source && string.Equals(who.Username, plan.By.Username, StringComparison.OrdinalIgnoreCase);

    private bool CanDisable(PersonPlan plan) => Access.Can(context, Permissions.AdEnable) && Covers(Permissions.AdEnable, plan.Dn);

    /// <summary>every step's own permission on every person, and signing in again when a step wants that</summary>
    public IResult? Refuse(IEnumerable<PlanStep> steps, bool confirm, IReadOnlyList<(string User, string Dn)> people)
    {
        var kinds = steps.Select(step => PersonSteps.Of(step.Kind)).ToList();
        var needs = kinds.Select(kind => kind.Permission).Distinct().ToList();
        if (needs.Find(need => !Access.Can(context, need)) is { } missing)
        {
            return Access.Forbidden($"Access denied. This requires the {Permissions.NameOf(missing)} permission.");
        }

        var scoped = needs.FindAll(Permissions.Scoped.Contains);
        foreach (var (user, dn) in people)
        {
            if (scoped.Find(need => !Covers(need, dn)) is { } outside)
            {
                return Access.Forbidden($"Access denied. Your roles do not cover {user} for {Permissions.NameOf(outside)}.");
            }
        }

        var asksAgain = confirm || kinds.Exists(kind => kind.Confirm);
        return asksAgain ? context.RequestServices.GetRequiredService<Confirmations>().Refuse(context) : null;
    }
}
