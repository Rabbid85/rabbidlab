namespace RabbidLab.Server;

/// <summary>the Active Directory pages: setup, users, groups and computers</summary>
public static class DirectoryApi
{
    private const int HelpDays = 7;

    public static void MapDirectoryApi(this WebApplication app)
    {
        MapSetup(app);
        MapUsers(app);
        MapUserChanges(app);
        MapGroups(app);
        MapComputers(app);
    }

    private static void MapSetup(WebApplication app)
    {
        app.MapGet("/api/ad", GetState);
        app.MapPost("/api/ad/read-only", SetReadOnly);
        app.MapPost("/api/ad/disconnect", Disconnect);

        app.MapPost("/api/ad/look", (SetupForm form, HttpContext context, IDirectoryTools tools) =>
            UsersApi.Try(context, Permissions.AdConnect, async () =>
            {
                var look = await tools.Look(form.Domain, form.Username ?? "", form.Password ?? "", context.RequestAborted);
                return Results.Ok(look);
            }));

        app.MapPost("/api/ad/connect", (SetupForm form, HttpContext context, IDirectoryTools tools, ActivityLog log) =>
            UsersApi.Try(context, Permissions.AdConnect, async () =>
            {
                var warning = await tools.Connect(form, ActivityLog.Who(context), context.RequestAborted);
                var state = tools.State()!;
                log.Record(context, "users", "ad.connect", DescribeConnect(form, state), ResultOf(warning), warning);
                return Results.Ok(new { state, warning });
            }));

        app.MapPost("/api/ad/settings", (AdSettingsForm form, HttpContext context, IDirectoryTools tools, ActivityLog log) =>
            UsersApi.Try(context, Permissions.AdConnect, async () =>
            {
                await SaveSettings(form, tools, context.RequestAborted);
                var state = tools.State() ?? throw DirectoryTools.NotConfigured();
                log.Record(context, "users", "ad.settings", DescribeSettings(form, state));
                return Results.Ok(state);
            }));

        app.MapGet("/api/ad/places", (HttpContext context, IDirectoryTools tools) =>
            UsersApi.Try(
                context,
                Permissions.AdView,
                async () => Results.Ok(await tools.Places(context.RequestAborted)),
                change: false));
    }

    private static IResult GetState(HttpContext context, IDirectoryTools tools, Roles roles)
    {
        var canView = Access.Can(context, Permissions.AdView);
        var canConnect = Access.Can(context, Permissions.AdConnect);
        if (!canView && !canConnect)
        {
            return Access.NotAllowed();
        }

        // before there's a service account, only these may look around as the computer account
        var state = tools.State();
        var mayRead = state is null && (canConnect || Access.Can(context, Permissions.AdReadOnly));
        return Results.Ok(new
        {
            domain = tools.Domain,
            state,
            reading = mayRead ? tools.Reading() : null,
            canRead = state is null && canConnect && tools.CanReadHere,
            scoped = canView && roles.Reach(Who.Of(context.User), Permissions.AdView) is not null,
        });
    }

    private static IResult SetReadOnly(
        ReadOnlyForm form,
        HttpContext context,
        IDirectoryTools tools,
        Confirmations confirmations,
        ActivityLog log)
    {
        if (Access.RefuseUnless(context, Permissions.AdConnect) is { } refused)
        {
            return refused;
        }

        if (form.On && confirmations.Refuse(context) is { } unconfirmed)
        {
            return unconfirmed;
        }

        if (form.On && !tools.CanReadHere)
        {
            return Results.BadRequest(new
            {
                error = "This server cannot read Active Directory with its computer account. Configure the service account instead.",
            });
        }

        tools.ReadHere(form.On, ActivityLog.Who(context));
        if (form.On)
        {
            var title = $"Enabled read-only Active Directory access as {Environment.MachineName} for admins who can configure the service account";
            log.Record(context, "users", "ad.readonly.on", title);
        }
        else
        {
            log.Record(context, "users", "ad.readonly.off", "Disabled read-only Active Directory access");
        }

        return Results.Ok(new { });
    }

    private static IResult Disconnect(HttpContext context, IDirectoryTools tools, ActivityLog log)
    {
        if (Access.RefuseUnless(context, Permissions.AdConnect) is { } refused)
        {
            return refused;
        }

        var state = tools.State();
        tools.Disconnect();
        if (state is not null)
        {
            log.Record(context, "users", "ad.disconnect", $"Disconnected the AD service account {state.Account}");
        }

        return Results.Ok(new { account = state?.Account, made = state?.Made == true });
    }

    private static string DescribeConnect(SetupForm form, DirectoryToolsState state)
    {
        var isAdmin = state.Kind == "admin";
        if (form.Existing)
        {
            return $"Configured the AD service account as {state.Account}{(isAdmin ? ", a domain admin" : "")}";
        }

        return isAdmin
            ? $"Created the domain admin service account {state.Account} in {state.Domain}"
            : $"Created the service account {state.Account} in {state.Domain} with delegated permissions on {state.ScopeName}";
    }

    // the page sends one at a time, whatever got changed
    private static async Task SaveSettings(AdSettingsForm form, IDirectoryTools tools, CancellationToken stop)
    {
        await SavePlace("users", form.NewUsers, tools, stop);
        await SavePlace("groups", form.NewGroups, tools, stop);
        await SavePlace("computers", form.NewComputers, tools, stop);
        await SavePlace("leavers", form.LeaverOu, tools, stop);
        if (form.NewUserGroups is not null)
        {
            await tools.SetNewUserGroups(form.NewUserGroups, stop);
        }

        if (form.ArchiveShare is not null)
        {
            tools.SetArchiveShare(form.ArchiveShare);
        }
    }

    private static async Task SavePlace(string kind, string? dn, IDirectoryTools tools, CancellationToken stop)
    {
        if (dn is not null)
        {
            await tools.SetNewPlace(kind, dn, stop);
        }
    }

    private static string DescribeSettings(AdSettingsForm form, DirectoryToolsState state)
    {
        if (form.NewUserGroups is not null)
        {
            return state.NewUserGroups is { Count: > 0 } groups
                ? $"Set the groups every new AD user joins to {string.Join(", ", groups.Select(group => group.Name))}"
                : "Cleared the groups every new AD user joins";
        }

        if (form.LeaverOu is not null)
        {
            return state.LeaverOu.Length > 0
                ? $"Set the OU for offboarded users to {state.LeaverOuName}"
                : "Cleared the OU for offboarded users";
        }

        if (form.ArchiveShare is not null)
        {
            return state.ArchiveShare.Length > 0
                ? $"Set the share for archived home folders to {state.ArchiveShare}"
                : "Cleared the share for archived home folders";
        }

        if (form.NewGroups is not null)
        {
            return $"Set the default OU for new AD groups to {state.NewGroupsName}";
        }

        return form.NewComputers is not null
            ? $"Set the default OU for new AD computers to {state.NewComputersName}"
            : $"Set the default OU for new AD users to {state.NewUsersName}";
    }

    private static void MapUsers(WebApplication app)
    {
        app.MapGet("/api/ad/users", (HttpContext context, IDirectoryTools tools) =>
            UsersApi.Try(context, Permissions.AdView, async () =>
            {
                var (users, more) = await tools.Users(context.RequestAborted);
                return Results.Ok(new { users, more });
            }, change: false));

        app.MapGet("/api/ad/help", (HttpContext context, IDirectoryTools tools) =>
            UsersApi.Try(
                context,
                Permissions.AdView,
                async () => Results.Ok(await tools.ToHelp(HelpDays, context.RequestAborted)),
                change: false));

        app.MapGet("/api/ad/users/{username}", (string username, HttpContext context, IDirectoryTools tools) =>
            UsersApi.Try(
                context,
                Permissions.AdView,
                async () => Results.Ok(await tools.User(username, context.RequestAborted)),
                change: false));

        app.MapGet("/api/ad/find", (string? q, HttpContext context, IDirectoryTools tools) =>
            UsersApi.Try(
                context,
                Permissions.AdView,
                async () => Results.Ok(await tools.Find(q, context.RequestAborted)),
                change: false));
    }

    private static void MapUserChanges(WebApplication app)
    {
        app.MapPost("/api/ad/users", (NewAdUser form, HttpContext context, IDirectoryTools tools, ActivityLog log) =>
            UsersApi.Try(context, Permissions.AdCreate, async () =>
            {
                var made = MakePassword(form.Password);
                var (user, warning) = await tools.Create(form, made ?? form.Password!, context.RequestAborted);
                var place = user.Where.Length > 0 ? user.Where : tools.State()?.Domain;
                var title = $"Created the AD user {user.Username} in {place}";
                log.Record(context, "users", "ad.create", title, ResultOf(warning), warning, target: user.Username);
                return Results.Ok(new { user, warning, password = made });
            }, confirm: true));

        app.MapPost("/api/ad/users/{username}/password", (
            string username,
            PasswordReset form,
            HttpContext context,
            IDirectoryTools tools,
            ActivityLog log) =>
            UsersApi.Try(context, Permissions.AdPassword, async () =>
            {
                var made = MakePassword(form.Password);
                await tools.Password(username, made ?? form.Password!, form.MustChange, context.RequestAborted);
                log.Record(context, "users", "ad.password", $"Reset the password for {username}{MustChangeNote(form)}", target: username);
                return Results.Ok(new { password = made });
            }, confirm: true));

        app.MapPost("/api/ad/users/{username}/unlock", (
            string username,
            HttpContext context,
            IDirectoryTools tools,
            ActivityLog log) =>
            UsersApi.Try(context, Permissions.AdPassword, async () =>
            {
                await tools.Unlock(username, context.RequestAborted);
                log.Record(context, "users", "ad.unlock", $"Unlocked {username}", target: username);
                return Results.Ok();
            }));

        app.MapPost("/api/ad/users/{username}/enable", (
            string username,
            OnForm form,
            HttpContext context,
            IDirectoryTools tools,
            ActivityLog log) =>
            UsersApi.Try(context, Permissions.AdEnable, async () =>
            {
                await tools.Enable(username, form.On, context.RequestAborted);
                var action = form.On ? "ad.enable" : "ad.disable";
                log.Record(context, "users", action, $"{(form.On ? "Enabled" : "Disabled")} {username}", target: username);
                return Results.Ok();
            }));

        app.MapPost("/api/ad/users/{username}/groups", (
            string username,
            GroupsForm form,
            HttpContext context,
            IDirectoryTools tools,
            ActivityLog log) =>
            UsersApi.Try(context, Permissions.AdGroups, async () =>
            {
                var add = PlainText.Filled(form.Add);
                var remove = PlainText.Filled(form.Remove);
                var warning = await tools.ChangeGroups(username, add, remove, context.RequestAborted);
                var title = $"Changed group membership for {username}{MembershipWords.Groups(NamesOf(add), NamesOf(remove))}";
                log.Record(context, "users", "ad.groups", title, ResultOf(warning), warning, target: username);
                return Results.Ok(new { warning });
            }, confirm: true));

        app.MapPost("/api/ad/users/{username}/delete", (
            string username,
            HttpContext context,
            IDirectoryTools tools,
            ActivityLog log) =>
            UsersApi.Try(context, Permissions.AdDelete, async () =>
            {
                await tools.Delete(username, context.RequestAborted);
                log.Record(context, "users", "ad.delete", $"Deleted the AD user {username}", target: username);
                return Results.Ok();
            }));
    }

    private static void MapGroups(WebApplication app)
    {
        app.MapGet("/api/ad/groups", (string? q, HttpContext context, IDirectoryTools tools) =>
            UsersApi.Try(context, Permissions.AdView, async () =>
            {
                var (groups, more) = await tools.Groups(q, context.RequestAborted);
                UsersApi.SetMore(context, more);
                return Results.Ok(groups);
            }, change: false));

        app.MapGet("/api/ad/groups/members", (string dn, HttpContext context, IDirectoryTools tools) =>
            UsersApi.Try(context, Permissions.AdView, async () =>
            {
                var (members, more) = await tools.Members(dn, context.RequestAborted);
                UsersApi.SetMore(context, more);
                return Results.Ok(members);
            }, change: false));

        app.MapPost("/api/ad/groups", (NewAdGroup form, HttpContext context, IDirectoryTools tools, ActivityLog log) =>
            UsersApi.Try(context, Permissions.AdCreate, async () =>
            {
                var group = await tools.CreateGroup(form, context.RequestAborted);
                log.Record(context, "users", "ad.group.create", $"Created the AD group {group.Name}", target: group.Name);
                return Results.Ok(group);
            }));

        app.MapPost("/api/ad/groups/members", (GroupMembersForm form, HttpContext context, IDirectoryTools tools, ActivityLog log) =>
            UsersApi.Try(context, Permissions.AdGroups, async () =>
            {
                var group = form.Dn ?? "";
                var add = PlainText.Filled(form.Add);
                var remove = PlainText.Filled(form.Remove);
                var warning = await tools.ChangeMembers(group, add, remove, context.RequestAborted);
                var title = $"Changed members of {Ldap.Name(group)}{MembershipWords.Members(NamesOf(add), NamesOf(remove))}";
                log.Record(context, "users", "ad.group.members", title, ResultOf(warning), warning, target: Ldap.Name(group));
                return Results.Ok(new { warning });
            }, confirm: true));

        app.MapPost("/api/ad/groups/delete", (GroupMembersForm form, HttpContext context, IDirectoryTools tools, ActivityLog log) =>
            UsersApi.Try(context, Permissions.AdDelete, async () =>
            {
                var group = form.Dn ?? "";
                await tools.DeleteGroup(group, context.RequestAborted);
                log.Record(context, "users", "ad.group.delete", $"Deleted the AD group {Ldap.Name(group)}", target: Ldap.Name(group));
                return Results.Ok();
            }));
    }

    private static void MapComputers(WebApplication app)
    {
        app.MapGet("/api/ad/computers", (HttpContext context, IDirectoryTools tools) =>
            UsersApi.Try(context, Permissions.AdView, async () =>
            {
                var (computers, more) = await tools.Computers(context.RequestAborted);
                return Results.Ok(new { computers, more });
            }, change: false));

        app.MapPost("/api/ad/computers/{name}/enable", (
            string name,
            OnForm form,
            HttpContext context,
            IDirectoryTools tools,
            ActivityLog log) =>
            UsersApi.Try(context, Permissions.AdEnable, async () =>
            {
                await tools.EnableComputer(name, form.On, context.RequestAborted);
                var action = form.On ? "ad.computer.enable" : "ad.computer.disable";
                log.Record(context, "users", action, $"{(form.On ? "Enabled" : "Disabled")} the computer {name} in AD", target: name);
                return Results.Ok();
            }));

        app.MapPost("/api/ad/computers/{name}/delete", (
            string name,
            HttpContext context,
            IDirectoryTools tools,
            ActivityLog log) =>
            UsersApi.Try(context, Permissions.AdDelete, async () =>
            {
                await tools.DeleteComputer(name, context.RequestAborted);
                log.Record(context, "users", "ad.computer.delete", $"Deleted the computer {name} from AD", target: name);
                return Results.Ok();
            }));
    }

    /// <summary>null when they typed their own, only a made up one is shown back</summary>
    internal static string? MakePassword(string? typed) => string.IsNullOrEmpty(typed) ? Passwords.Make() : null;

    internal static string MustChangeNote(PasswordReset form) => form.MustChange ? " (must change at next sign-in)" : "";

    internal static string ResultOf(string? warning) => warning is null ? "ok" : "warning";

    private static List<string> NamesOf(List<string> dns) => [.. dns.Select(Ldap.Name)];
}
