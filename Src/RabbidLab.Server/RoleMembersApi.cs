namespace RabbidLab.Server;

/// <summary>giving a role, changing or taking away an assignment, and finding who to give it to</summary>
public static class RoleMembersApi
{
    private const int MostFound = 40;

    public static void MapRoleMembersApi(this WebApplication app)
    {
        app.MapPost("/api/roles/{id}/members", Add);
        app.MapPost("/api/roles/{id}/members/edit", Edit);
        app.MapPost("/api/roles/{id}/members/remove", Remove);
        app.MapGet("/api/roles/search", Search);
    }

    // everyone has User anyway, that one doesn't want Confirm it's you
    private static IResult? Refuse(HttpContext context, string roleId, Confirmations confirm) =>
        Access.RefuseUnless(context, Permissions.AccessMembers) ?? (roleId == Roles.User ? null : confirm.Refuse(context));

    private static async Task<IResult> Add(
        string id,
        MemberForm form,
        HttpContext context,
        Roles roles,
        Accounts accounts,
        IDirectory directory,
        IDomainFinder finder,
        Confirmations confirm,
        ActivityLog log,
        CancellationToken stop)
    {
        if (Refuse(context, id, confirm) is { } refused)
        {
            return refused;
        }
        if (form.Kind == Member.Everyone && accounts.Directory is null)
        {
            return RolesApi.Problem("Active Directory is not configured.");
        }
        if (form.Kind is Member.Group or Member.Person
            && await NotInDomain(form, accounts.Directory, directory, finder, stop) is { } notFound)
        {
            return RolesApi.Problem(notFound);
        }
        if (roles.AddMember(id, form, Who.Of(context.User)) is { } problem)
        {
            return RolesApi.Problem(problem);
        }

        log.Record(
            context,
            "access",
            "role.member.add",
            $"Gave {RolesApi.NameOf(roles, id)} to {Words(form)}",
            detail: Terms(form),
            target: Words(form));
        return Results.Ok();
    }

    // so a typo isn't saved as a member
    private static async Task<string?> NotInDomain(MemberForm form, DirectorySignIn? domain,
        IDirectory directory, IDomainFinder finder, CancellationToken stop)
    {
        if (domain is null)
        {
            return "Active Directory is not configured. Add local accounts instead.";
        }

        var name = form.Name?.Trim() ?? "";
        try
        {
            var found = await directory.Search(domain.Domain, await finder.Host(domain.Domain, domain.Server, stop), name, stop);
            var isThere = found is null
                || found.Entries.Any(entry => entry.Kind == form.Kind && string.Equals(entry.Name, name, StringComparison.OrdinalIgnoreCase));
            var what = form.Kind == Member.Group ? "group" : "account";
            return isThere ? null : $"The {what} {name} was not found in {domain.Domain}.";
        }
        catch (DirectoryProblem)
        {
            // can't look right now, take it as typed
            return null;
        }
    }

    private static IResult Edit(string id, MemberForm form, HttpContext context, Roles roles, Confirmations confirm, ActivityLog log)
    {
        if (Refuse(context, id, confirm) is { } refused)
        {
            return refused;
        }
        if (roles.EditMember(id, form, Who.Of(context.User)) is { } problem)
        {
            return RolesApi.Problem(problem);
        }

        log.Record(
            context,
            "access",
            "role.member.change",
            $"Changed {Words(form)}'s {RolesApi.NameOf(roles, id)} assignment",
            detail: Terms(form),
            target: Words(form));
        return Results.Ok();
    }

    private static IResult Remove(string id, MemberForm form, HttpContext context, Roles roles, ActivityLog log)
    {
        if (Access.RefuseUnless(context, Permissions.AccessMembers) is { } refused)
        {
            return refused;
        }
        if (roles.RemoveMember(id, form.Kind, form.Name, Who.Of(context.User)) is { } problem)
        {
            return RolesApi.Problem(problem);
        }

        log.Record(
            context,
            "access",
            "role.member.remove",
            $"Removed {Words(form)} from {RolesApi.NameOf(roles, id)}",
            target: Words(form));
        return Results.Ok();
    }

    private static string Words(MemberForm form) => Member.Words(form.Kind, form.Name?.Trim(), form.Display?.Trim());

    private static string Terms(MemberForm form)
    {
        List<string> terms =
        [
            form.Scope is { Count: > 0 } scope ? $"Where: {string.Join(", ", scope.Select(RolesView.Place))}." : "Where: everywhere its role reaches.",
            form.Ends is { } ends ? $"Ends: {DateTime.SpecifyKind(ends, DateTimeKind.Utc):yyyy-MM-dd HH:mm} UTC." : "Ends: never.",
        ];
        if (!string.IsNullOrEmpty(form.Reason))
        {
            terms.Add($"Reason: {form.Reason.Trim()}");
        }
        return string.Join(" ", terms);
    }

    private static async Task<IResult> Search(string? q, HttpContext context, Accounts accounts,
        IDirectory directory, IDomainFinder finder, CancellationToken stop)
    {
        if (!Access.Can(context, Permissions.AccessMembers))
        {
            return Access.NotAllowed();
        }

        var text = q?.Trim() ?? "";
        List<object> entries = [];
        var more = false;
        string? problem = null;
        if (accounts.Directory is { } domain)
        {
            if ("everyone".StartsWith(text, StringComparison.OrdinalIgnoreCase))
            {
                entries.Add(new
                {
                    kind = Member.Everyone,
                    name = "ad",
                    display = "Everyone in Active Directory",
                    description = $"Any account that can sign in to {domain.Domain} or a trusted domain",
                });
            }
            try
            {
                var found = await directory.Search(domain.Domain, await finder.Host(domain.Domain, domain.Server, stop), text, stop);
                if (found is null)
                {
                    problem = $"This computer cannot search {domain.Domain}. Enter the exact name of the group or account.";
                }
                else
                {
                    entries.AddRange(found.Entries.Take(MostFound)
                        .Select(entry => new { kind = entry.Kind,
                            name = entry.Name, display = entry.Display, description = entry.Description }));
                    more = found.More || found.Entries.Count > MostFound;
                }
            }
            catch (DirectoryProblem e)
            {
                problem = e.Message;
            }
        }

        entries.AddRange(accounts.List()
            .Where(account => account.Username.Contains(text, StringComparison.OrdinalIgnoreCase))
            .Select(account => new { kind = Member.Local, name = account.Username, display = (string?) null, description = "Local account" }));
        return Results.Ok(new { entries, more, problem, domain = accounts.Directory?.Domain });
    }
}
