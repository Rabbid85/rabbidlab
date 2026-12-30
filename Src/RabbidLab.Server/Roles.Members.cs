namespace RabbidLab.Server;

// who is in a role
public sealed partial class Roles
{
    private const int MostReason = 300;

    /// <summary>null means they have it now</summary>
    public string? AddMember(string id, MemberForm form, Who by) => Edit(id, (file, role) =>
    {
        if (OutOfReach(file, by, role, "give this role") is { } refused)
        {
            return refused;
        }

        var kind = form.Kind ?? "";
        var name = kind == Member.Everyone ? "ad" : form.Name?.Trim() ?? "";
        if (kind is not (Member.Group or Member.Person or Member.Local or Member.Everyone) || name.Length is 0 or > 256)
        {
            return "Select a group, user or local account to add.";
        }
        if (kind == Member.Local && accounts.Find(name) is null)
        {
            return $"The local account {name} does not exist.";
        }
        if (MemberOf(role, kind, name) is not null)
        {
            var who = Member.Words(kind, name);
            return $"{(kind == Member.Person ? who : char.ToUpperInvariant(who[0]) + who[1..])} is already a member of {role.Name}.";
        }

        var display = form.Display?.Trim();
        var member = new Member
        {
            Kind = kind,
            Name = name,
            Display = string.IsNullOrEmpty(display) ? null : display,
            Added = Now,
            AddedBy = by.Username,
        };
        if (SetTerms(file, role, member, form, by) is { } problem)
        {
            return problem;
        }

        role.Members.Add(member);
        return null;
    });

    /// <summary>where it works, until when and why. The same checks as giving it</summary>
    public string? EditMember(string id, MemberForm form, Who by) => Edit(id, (file, role) =>
    {
        if (OutOfReach(file, by, role, "change who has this role") is { } refused)
        {
            return refused;
        }
        if (MemberOf(role, form.Kind, form.Name) is not { } member)
        {
            return "This assignment no longer exists.";
        }

        var changed = new Member();
        if (SetTerms(file, role, changed, form, by) is { } problem)
        {
            return problem;
        }

        var othersStay = role.Members.Any(other => other != member && other.Ends is null);
        if (role.Id == Admin && changed.Ends is not null && !othersStay)
        {
            return "The Administrator role must keep someone without an end date.";
        }

        member.Scope = changed.Scope;
        member.Ends = changed.Ends;
        member.Reason = changed.Reason;
        return null;
    });

    /// <summary>null means they're out</summary>
    public string? RemoveMember(string id, string? kind, string? name, Who by) => Edit(id, (file, role) =>
    {
        if (OutOfReach(file, by, role, "take this role away") is { } refused)
        {
            return refused;
        }
        if (MemberOf(role, kind, name) is not { } member)
        {
            return "This member is no longer in the role.";
        }
        if (role.Id == Admin && role.Members.Count == 1)
        {
            return "The Administrator role must have at least one member. Add another member first.";
        }

        role.Members.Remove(member);
        return null;
    });

    private static Member? MemberOf(Role role, string? kind, string? name) =>
        role.Members.Find(member => member.Kind == kind && PlainText.IsSame(member.Name, name));

    // someone with a scope of their own has to name OUs inside it
    private string? SetTerms(RolesFile file, Role role, Member member, MemberForm form, Who by)
    {
        var scope = WithoutNested(form.Scope ?? []);
        if (ScopeProblem(scope, "An assignment can cover") is { } wrongScope)
        {
            return wrongScope;
        }

        var covered = scope.Count > 0 ? scope : role.Scope;
        if (role.Id != Admin
            && role.Permissions.Where(Permissions.Scoped.Contains).Any(permission => !Covers(Reach(file, by, permission), covered)))
        {
            return "This assignment can't reach further in Active Directory than your own roles do. Select OUs inside your own.";
        }

        DateTime? ends = form.Ends is { } end ? DateTime.SpecifyKind(end, DateTimeKind.Utc) : null;
        if (ends <= Now || ends > Now.AddYears(5))
        {
            return "Select an end date in the next five years.";
        }

        var reason = form.Reason?.Trim() ?? "";
        if (reason.Length > MostReason)
        {
            return $"The reason can be up to {MostReason} characters.";
        }

        member.Scope = scope;
        member.Ends = ends;
        member.Reason = reason.Length > 0 ? reason : null;
        return null;
    }

    /// <summary>straight in, for --add-admin</summary>
    public void Grant(string id, Member member) => Edit(id, (_, role) =>
    {
        if (MemberOf(role, member.Kind, member.Name) is not null)
        {
            return "Already in it.";
        }

        member.Added = DateTime.UtcNow;
        member.AddedBy ??= Product.Title;
        role.Members.Add(member);
        return null;
    });

    /// <summary>first run: whoever sets it up is Administrator, everyone in AD is User when AD is used</summary>
    public void SetUp(Member admin, Member? everyone)
    {
        lock (store.Gate)
        {
            var file = Defaults();
            AddFromSetup(file.Roles[0], admin);
            if (everyone is not null)
            {
                AddFromSetup(file.Roles[^1], everyone);
            }
            Save(file);
        }
    }

    private static void AddFromSetup(Role role, Member member)
    {
        member.Added = DateTime.UtcNow;
        member.AddedBy = "Setup";
        role.Members.Add(member);
    }
}
