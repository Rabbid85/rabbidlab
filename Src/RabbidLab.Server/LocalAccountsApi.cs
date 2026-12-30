namespace RabbidLab.Server;

/// <summary>Rabbid Lab's own accounts. Every one has User</summary>
public static class LocalAccountsApi
{
    public static void MapLocalAccountsApi(this WebApplication app)
    {
        app.MapPost("/api/accounts", Create);
        app.MapPost("/api/accounts/{username}/password", SetPassword);
        app.MapPost("/api/accounts/{username}/remove", Remove);
    }

    private static bool IsOwn(HttpContext context, string username) =>
        context.User.FindFirst("source")?.Value == SignIn.Local
        && string.Equals(username, context.User.Identity?.Name, StringComparison.OrdinalIgnoreCase);

    private static IResult Create(AccountForm form, HttpContext context, Accounts accounts,
        Roles roles, Confirmations confirm, ActivityLog log)
    {
        if ((Access.RefuseUnless(context, Permissions.AccessLocal) ?? confirm.Refuse(context)) is { } refused)
        {
            return refused;
        }

        var by = Who.Of(context.User);
        var wanted = form.Roles ?? [];
        if (wanted.Count > 0 && !Access.Can(context, Permissions.AccessMembers))
        {
            return RolesApi.Problem("Your roles do not allow you to assign roles. Create the account without roles.");
        }

        var managed = roles.Managed(by);
        if (wanted.Find(id => !managed.Contains(id)) is { } beyond)
        {
            return RolesApi.Problem($"You cannot add members to {roles.Find(beyond)?.Name ?? "that role"}.");
        }
        if (accounts.Create(form.Username, form.Password) is { } problem)
        {
            return RolesApi.Problem(problem);
        }

        var username = form.Username!.Trim();
        foreach (var id in wanted.Where(id => id != Roles.User).Distinct())
        {
            if (roles.AddMember(id, new(Member.Local, username), by) is { } notGiven)
            {
                // no account without a role it was made for
                roles.Forget(username, by, () => accounts.Remove(username));
                return RolesApi.Problem(notGiven);
            }
        }
        log.Record(context, "access", "account.add", $"Added the local account {username}", target: username);
        return Results.Ok();
    }

    private static IResult SetPassword(
        string username,
        PasswordForm form,
        HttpContext context,
        Accounts accounts,
        Roles roles,
        Confirmations confirm,
        SignInLocks locks,
        ActivityLog log)
    {
        if ((Access.RefuseUnless(context, Permissions.AccessLocal) ?? confirm.Refuse(context)) is { } refused)
        {
            return refused;
        }
        if (!IsOwn(context, username) && roles.Refuses(username, Who.Of(context.User)) is { } above)
        {
            return RolesApi.Problem(above);
        }
        if (accounts.SetPassword(username, form.Password) is { } problem)
        {
            return RolesApi.Problem(problem);
        }

        // the browsers it was remembered on are strangers again
        locks.ForgetBrowsers(SignInLocks.Key(SignIn.Local, username));
        log.Record(context, "access", "account.password", $"Set a new password for {username}", target: username);
        return Results.Ok();
    }

    private static IResult Remove(string username, HttpContext context, Accounts accounts, Roles roles, ActivityLog log)
    {
        if (Access.RefuseUnless(context, Permissions.AccessLocal) is { } refused)
        {
            return refused;
        }
        if (IsOwn(context, username))
        {
            return RolesApi.Problem("You cannot remove the account you are signed in with.");
        }
        if (roles.Forget(username, Who.Of(context.User), () => accounts.Remove(username)) is { } problem)
        {
            return RolesApi.Problem(problem);
        }

        log.Record(context, "access", "account.remove", $"Removed the local account {username}", target: username);
        return Results.Ok();
    }
}
