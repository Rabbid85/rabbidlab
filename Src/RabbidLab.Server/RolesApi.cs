namespace RabbidLab.Server;

/// <summary>Roles and people API: roles, their members and assignments, everyone who has signed in, and local accounts. Viewing needs See roles; only a higher tier can change or assign a role (Roles.cs).</summary>
public static class RolesApi
{
    public static void MapRolesApi(this WebApplication app)
    {
        app.MapGet("/api/roles", (HttpContext context, Roles roles, Accounts accounts, Mfa mfa, CompanySignIn company) =>
        {
            if (!Access.Can(context, Permissions.AccessView))
            {
                return Access.NotAllowed();
            }
            var me = Who.Of(context.User);
            var f = roles.Snapshot();
            var mine = roles.Of(me);
            var managed = roles.Managed(me);
            // Company sign-in, while it is on: which accounts are set to it (CompanySignIn.cs). Only AD accounts of the domain that is set up can be.
            var live = accounts.Directory is null ? null : company.Live;
            var set = company.People();
            return Results.Ok(new
            {
                catalog = Permissions.Shown(),
                scoped = Permissions.Scoped,
                roles = f.Roles.Select(r => new
                {
                    id = r.Id,
                    name = r.Name,
                    about = r.About,
                    color = r.Color,
                    tier = r.Tier,
                    // Its own level in each group of computers that has one, and what a group made later starts with (DeviceGroups.cs). Administrator has all of it everywhere.
                    levels = r.Levels,
                    newGroups = r.Id == Roles.Admin ? DeviceGroups.Remove : r.NewGroups,
                    // Its own level for each device policy that has one, and what a policy made later starts with (DevicePolicies.cs).
                    policies = r.Policies,
                    newPolicies = r.Id == Roles.Admin ? DevicePolicies.Delete : r.NewPolicies,
                    // Its level for each script category set apart, for every other category, and for each script of its own (ScriptAccess.cs).
                    scriptCategories = r.ScriptCategories,
                    scriptDefault = ScriptAccess.Default(r),
                    scriptOwn = r.ScriptOwn,
                    permissions = r.Id == Roles.Admin ? [.. Permissions.All] : r.Permissions,
                    scope = r.Scope.Select(d => new { dn = d, path = Place(d) }),
                    mfa = r.Mfa,
                    members = r.Members.Select(m => new { kind = m.Kind, name = m.Name, display = m.Display, added = m.Added, addedBy = m.AddedBy,
                        scope = m.Scope.Select(d => new { dn = d, path = Place(d) }), ends = m.Ends, reason = m.Reason }),
                    builtIn = r.Id is Roles.Admin or Roles.User,
                    manage = managed.Contains(r.Id),
                }),
                people = f.People.OrderByDescending(p => p.LastSignIn).Select(p => new
                {
                    source = p.Source,
                    username = p.Username,
                    name = p.Name,
                    domain = p.Domain,
                    groups = p.Groups,
                    lastSignIn = p.LastSignIn,
                    mfa = mfa.Since(p.Source, p.Username),
                    // Reset and not set up again since: waiting for its one-time code, or expired (reset it again).
                    mfaReset = mfa.ResetExpired(p.Source, p.Username) ? "expired" : mfa.ResetWaiting(p.Source, p.Username) ? "waiting" : null,
                    // company: signs in with the company. password: with its password and code. null: nothing to set (company sign-in is off, or the account is not one it can sign in).
                    signIn = live is null || p.Source != SignIn.Directory || p.Username.Contains('@') ? null : set.Contains(p.Username.ToLowerInvariant()) ? "company" : "password",
                    companyLast = live is null || p.Source != SignIn.Directory ? null : company.LastUsed(p.Username),
                }),
                company = live is null ? null : new { kind = live.Kind, name = CompanySignIn.Name(live.Kind), word = CompanySignIn.Word(live.Kind), change = mine.Any(r => r.Id == Roles.Admin) },
                local = accounts.List().Select(a => new { username = a.Username, created = a.Created }),
                domain = accounts.Directory?.Domain,
                machine = Environment.MachineName,
                windowsAdmins = OperatingSystem.IsWindows(),
                me = new
                {
                    username = me.Username, source = me.Source, roles = mine.Select(r => r.Id), tier = mine.Select(r => r.Tier).DefaultIfEmpty(2).Min(), can = roles.Allowed(me).Order(),
                    // The highest level they may set for new groups: their own.
                    newGroups = mine.Any(r => r.Id == Roles.Admin) ? DeviceGroups.Remove : mine.Select(r => r.NewGroups).DefaultIfEmpty(DeviceGroups.None).Max(),
                    newPolicies = roles.PolicyNew(me),
                },
            });
        });

        // Your own roles: how each reached you, where it counts, until when, and what it allows. Anyone signed in reads their own, and only their own.
        app.MapGet("/api/me/roles", (HttpContext context, Roles roles, DeviceGroups groups, DevicePolicies policies, DeviceScripts scripts) => Results.Ok(new
        {
            levels = DeviceGroups.LevelNames,
            policyLevels = DevicePolicies.LevelNames,
            scriptLevels = ScriptAccess.LevelNames,
            catalog = Permissions.Shown(),
            scoped = Permissions.Scoped,
            roles = roles.Held(Who.Of(context.User)).Select(h => new
            {
                id = h.Role.Id,
                name = h.Role.Name,
                about = h.Role.About,
                color = h.Role.Color,
                tier = h.Role.Tier,
                permissions = h.Role.Id == Roles.Admin ? [.. Permissions.All] : h.Role.Permissions,
                // The groups of computers it has a level in, and the level. None of it for Administrator: every computer.
                computers = h.Role.Id == Roles.Admin ? null
                    : groups.All().Select(g => new { name = g.Name, inside = g.Parent is not null, level = Roles.LevelIn(h.Role, groups.Chain(g.Id)) }).Where(x => x.level > DeviceGroups.None),
                // The device policies it has a level for, and the level. None of it for Administrator: every policy.
                policies = h.Role.Id == Roles.Admin ? null : policies.All().Select(p => new { name = p.Name, level = Roles.PolicyLevel(h.Role, p.Id) }).Where(x => x.level > DevicePolicies.None),
                // The script categories it has a level for, and the level. None of it for Administrator: every script.
                scripts = h.Role.Id == Roles.Admin ? null : scripts.Categories().Select(c => new { name = c, level = ScriptAccess.InCategory(h.Role, c) }).Where(x => x.level > ScriptAccess.None),
                scope = h.Role.Scope.Select(d => new { dn = d, path = Place(d) }),
                through =
 h.Through.Select(m => new { kind = m.Kind, name = m.Name, scope = m.Scope.Select(d => new { dn = d, path = Place(d) }), ends = m.Ends }),
            }),
        }));

        app.MapPost("/api/roles", (RoleForm form, HttpContext context, Roles roles, DeviceGroups groups, DevicePolicies policies, DeviceScripts scripts, Confirmations confirm, ActivityLog log) =>
        {
            if (Access.RefuseUnless(context, Permissions.AccessRoles) is { } refused)
            {
                return refused;
            }
            // A role made with permissions, a level in a group or a level for a policy (New role's window) is a grant, so it needs Confirm it's you, as a change that adds them does.
            var given = form.Permissions ?? [];
            var levelled = form.Levels?.Values.Any(l => l > DeviceGroups.None) == true || form.NewGroups > DeviceGroups.None
                || form.Policies?.Values.Any(l => l > DevicePolicies.None) == true || form.NewPolicies > DevicePolicies.None
                || form.ScriptCategories?.Values.Any(l => l > ScriptAccess.None) == true || form.ScriptDefault > ScriptAccess.None || form.ScriptOwn?.Values.Any(l => l > ScriptAccess.None) == true;
            if ((given.Count > 0 || levelled) && confirm.Refuse(context) is { } unconfirmed)
            {
                return unconfirmed;
            }
            var by = Who.Of(context.User);
            var (role, problem) = roles.Create(form.Name, form.About, form.Color, form.Copy, by, form.Tier);
            if (role is null)
            {
                return Results.BadRequest(new { error = problem });
            }
            if ((given.Count > 0 || form.Levels is not null || form.NewGroups is not null || form.Policies is not null || form.NewPolicies is not null
                    || form.ScriptCategories is not null || form.ScriptDefault is not null || form.ScriptOwn is not null)
                && roles.Change(role.Id, role.Name, role.About, role.Color, given.Count > 0 ? given : null, by, levels: form.Levels, newGroups: form.NewGroups, groups: groups.All(),
                    policies: form.Policies, newPolicies: form.NewPolicies, allPolicies: policies.All(),
                    scriptCategories: form.ScriptCategories, scriptDefault: form.ScriptDefault, scriptOwn: form.ScriptOwn, categories: scripts.Categories(), scripts: scripts.All()) is { } refusedPermissions)
            {
                roles.Delete(role.Id, by);
                return Results.BadRequest(new { error = refusedPermissions });
            }
            log.Record(context, "access", "role.add", $"Created the role {role.Name} in tier {role.Tier}");
            return Results.Ok(new { id = role.Id });
        });

        app.MapPost("/api/roles/{id}", (string id, RoleForm form, HttpContext context, Roles roles, DeviceGroups groups, DevicePolicies policies, DeviceScripts scripts, Confirmations confirm, ActivityLog log) =>
        {
            if (Access.RefuseUnless(context, Permissions.AccessRoles) is { } refused)
            {
                return refused;
            }
            var before = roles.Find(id);
            // Granting more (permissions, a higher tier, or a higher level in a group of computers or for a device policy) needs Confirm it's you. A rename, a colour or removing something doesn't.
            var all = groups.All();
            var every = policies.All();
            var (categories, library) = (scripts.Categories(), scripts.All());
            if (before is not null && ((form.Permissions ?? []).Except(before.Permissions).Any() || form.Tier < before.Tier || roles.Raises(id, form.Levels, form.NewGroups, all)
                || roles.RaisesPolicies(id, form.Policies, form.NewPolicies, every) || roles.RaisesScripts(id, form.ScriptCategories, form.ScriptDefault, form.ScriptOwn, categories, library))
                && confirm.Refuse(context) is { } unconfirmed)
            {
                return unconfirmed;
            }
            if (roles.Change(id, form.Name, form.About, form.Color, form.Permissions, Who.Of(context.User), form.Scope, form.Tier, form.Levels, form.NewGroups, all, form.Policies, form.NewPolicies, every,
                form.ScriptCategories, form.ScriptDefault, form.ScriptOwn, categories, library) is { } problem)
            {
                return Results.BadRequest(new { error = problem });
            }
            var after = roles.Find(id) ?? before!;
            log.Record(context, "access", "role.change", $"Changed the role {after.Name}", detail: Changes(before!, after, all, every, categories, library));
            return Results.Ok();
        });

        // MFA is required for everyone since 1.1.296, so the per-role switch is gone. An old page gets told so.
        app.MapPost("/api/roles/{id}/mfa", (string id, HttpContext context) =>
            Access.RefuseUnless(context, Permissions.AccessRoles) ?? Results.BadRequest(new { error = "MFA is required for everyone. Roles no longer have their own MFA setting." }));

        app.MapPost("/api/roles/{id}/delete", (string id, HttpContext context, Roles roles, ActivityLog log) =>
        {
            if (Access.RefuseUnless(context, Permissions.AccessRoles) is { } refused)
            {
                return refused;
            }
            var name = roles.Find(id)?.Name;
            if (roles.Delete(id, Who.Of(context.User)) is { } problem)
            {
                return Results.BadRequest(new { error = problem });
            }
            log.Record(context, "access", "role.delete", $"Deleted the role {name}");
            return Results.Ok();
        });

        // A group or person from Active Directory, a local account, or everyone in Active Directory, into a role.
        app.MapPost("/api/roles/{id}/members", async (string id, MemberForm form, HttpContext context, Roles roles, Accounts accounts, IDirectory directory,
            IDomainFinder finder, Confirmations confirm, ActivityLog log, CancellationToken stop) =>
        {
            // Putting someone in a role gives them what it allows, so it takes Confirm it's you. Everyone has User anyway.
            if ((Access.RefuseUnless(context, Permissions.AccessMembers) ?? (id == Roles.User ? null : confirm.Refuse(context))) is { } refused)
            {
                return refused;
            }
            var name = form.Name?.Trim() ?? "";
            // Look up the group or user in the domain first (when this computer can), so a typo isn't saved as a member.
            if (form.Kind is Member.Group or Member.Person)
            {
                if (accounts.Directory is not { } d)
                {
                    return Results.BadRequest(new { error = "Active Directory is not configured. Add local accounts instead." });
                }
                try
                {
                    var found = await directory.Search(d.Domain, await finder.Host(d.Domain, d.Server, stop), name, stop);
                    if (found is not null && !found.Entries.Any(e => e.Kind == form.Kind && string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase)))
                    {
                        return Results.BadRequest(new { error = $"The {(form.Kind == Member.Group ? "group" : "account")} {name} was not found in {d.Domain}." });
                    }
                }
                catch (DirectoryProblem)
                {
                    // Can't look now: taken as typed.
                }
            }
            if (form.Kind == Member.Everyone && accounts.Directory is null)
            {
                return Results.BadRequest(new { error = "Active Directory is not configured." });
            }
            if (roles.AddMember(id, form.Kind, name, form.Display, Who.Of(context.User), form.Scope, form.Ends, form.Reason) is { } problem)
            {
                return Results.BadRequest(new { error = problem });
            }
            log.Record(context, "access", "role.member.add", $"Gave {RoleName(roles, id)} to {Said(form)}", detail: Terms(form));
            return Results.Ok();
        });

        // Where an assignment works, when it ends and why. Widening it takes Confirm it's you, as giving it did.
        app.MapPost("/api/roles/{id}/members/edit", (string id, MemberForm form, HttpContext context, Roles roles, Confirmations confirm, ActivityLog log) =>
        {
            if ((Access.RefuseUnless(context, Permissions.AccessMembers) ?? (id == Roles.User ? null : confirm.Refuse(context))) is { } refused)
            {
                return refused;
            }
            if (roles.EditMember(id, form.Kind, form.Name, Who.Of(context.User), form.Scope, form.Ends, form.Reason) is { } problem)
            {
                return Results.BadRequest(new { error = problem });
            }
            log.Record(context, "access", "role.member.change", $"Changed {Said(form)}'s {RoleName(roles, id)} assignment", detail: Terms(form));
            return Results.Ok();
        });

        app.MapPost("/api/roles/{id}/members/remove", (string id, MemberForm form, HttpContext context, Roles roles, ActivityLog log) =>
        {
            if (Access.RefuseUnless(context, Permissions.AccessMembers) is { } refused)
            {
                return refused;
            }
            if (roles.RemoveMember(id, form.Kind, form.Name, Who.Of(context.User)) is { } problem)
            {
                return Results.BadRequest(new { error = problem });
            }
            log.Record(context, "access", "role.member.remove", $"Removed {Said(form)} from {RoleName(roles, id)}");
            return Results.Ok();
        });

        // For Add people: groups and people in Active Directory, local accounts, and everyone, matching what's typed.
        app.MapGet("/api/roles/search", async (string? q, HttpContext context, Accounts accounts, IDirectory directory, IDomainFinder finder, CancellationToken stop) =>
        {
            if (!Access.Can(context, Permissions.AccessMembers))
            {
                return Access.NotAllowed();
            }
            var text = q?.Trim() ?? "";
            List<object> entries = [];
            var more = false;
            string? problem = null;
            if (accounts.Directory is { } d)
            {
                if (text.Length == 0 || "everyone".StartsWith(text, StringComparison.OrdinalIgnoreCase))
                {
                    entries.Add(new { kind = Member.Everyone, name = "ad", display = "Everyone in Active Directory", description = $"Any account that can sign in to {d.Domain} or a trusted domain" });
                }
                try
                {
                    var found = await directory.Search(d.Domain, await finder.Host(d.Domain, d.Server, stop), text, stop);
                    if (found is null)
                    {
                        problem = $"This computer cannot search {d.Domain}. Enter the exact name of the group or account.";
                    }
                    else
                    {
                        entries.AddRange(found.Entries.Take(40).Select(e => new { kind = e.Kind, name = e.Name, display = e.Display, description = e.Description }));
                        more = found.More || found.Entries.Count > 40;
                    }
                }
                catch (DirectoryProblem e)
                {
                    problem = e.Message;
                }
            }
            entries.AddRange(accounts.List().Where(a => a.Username.Contains(text, StringComparison.OrdinalIgnoreCase))
                .Select(a => new { kind = Member.Local, name = a.Username, display = (string?) null, description = (string?) "Local account" }));
            return Results.Ok(new { entries, more, problem, domain = accounts.Directory?.Domain });
        });

        // Rabbid Lab's own accounts: everyone has User, and they can go in other roles too.
        app.MapPost("/api/accounts", (AccountForm form, HttpContext context, Accounts accounts, Roles roles, Confirmations confirm, ActivityLog log) =>
        {
            if ((Access.RefuseUnless(context, Permissions.AccessLocal) ?? confirm.Refuse(context)) is { } refused)
            {
                return refused;
            }
            var by = Who.Of(context.User);
            var wanted = form.Roles ?? [];
            if (wanted.Count > 0 && !Access.Can(context, Permissions.AccessMembers))
            {
                return Results.BadRequest(new { error = "Your roles do not allow you to assign roles. Create the account without roles." });
            }
            var managed = roles.Managed(by);
            if (wanted.FirstOrDefault(id => !managed.Contains(id)) is { } beyond)
            {
                return Results.BadRequest(new { error = $"You cannot add members to {roles.Find(beyond)?.Name ?? "that role"}." });
            }
            if (accounts.Create(form.Username, form.Password) is { } problem)
            {
                return Results.BadRequest(new { error = problem });
            }
            var username = form.Username!.Trim();
            foreach (var id in wanted.Where(id => id != Roles.User))
            {
                roles.AddMember(id, Member.Local, username, null, by);
            }
            log.Record(context, "access", "account.add", $"Added the local account {username}");
            return Results.Ok();
        });

        app.MapPost("/api/accounts/{username}/password", (string username, PasswordForm form, HttpContext context, Accounts accounts, Roles roles, Confirmations confirm, SignInLocks locks, ActivityLog log) =>
        {
            if ((Access.RefuseUnless(context, Permissions.AccessLocal) ?? confirm.Refuse(context)) is { } refused)
            {
                return refused;
            }
            // Anyone can change their own password. For others, only accounts in roles they manage.
            if (!Self(context, username) && roles.Refuses(username, Who.Of(context.User)) is { } above)
            {
                return Results.BadRequest(new { error = above });
            }
            if (accounts.SetPassword(username, form.Password) is { } problem)
            {
                return Results.BadRequest(new { error = problem });
            }
            locks.ForgetBrowsers(SignInLocks.Key(SignIn.Local, username)); // the browsers remembered for it are strangers again
            log.Record(context, "access", "account.password", $"Set a new password for {username}");
            return Results.Ok();
        });

        app.MapPost("/api/accounts/{username}/remove", (string username, HttpContext context, Accounts accounts, Roles roles, ActivityLog log) =>
        {
            if (Access.RefuseUnless(context, Permissions.AccessLocal) is { } refused)
            {
                return refused;
            }
            if (Self(context, username))
            {
                return Results.BadRequest(new { error = "You cannot remove the account you are signed in with." });
            }
            if (roles.Forget(username, Who.Of(context.User), () => accounts.Remove(username)) is { } problem)
            {
                return Results.BadRequest(new { error = problem });
            }
            log.Record(context, "access", "account.remove", $"Removed the local account {username}");
            return Results.Ok();
        });
    }

    private static string Said(MemberForm form) => Roles.Words(form.Kind, form.Name?.Trim(), form.Display?.Trim());

    /// <summary>An assignment's terms in words, for the activity log: where, until when, and why.</summary>
    private static string Terms(MemberForm form) => string.Join(" ", new[]
    {
        form.Scope is { Count: > 0 } s ? $"Where: {string.Join(", ", s.Select(Place))}." : "Where: everywhere its role reaches.",
        form.Ends is { } e ? $"Ends: {DateTime.SpecifyKind(e, DateTimeKind.Utc):yyyy-MM-dd HH:mm} UTC." : "Ends: never.",
        form.Reason is { Length: > 0 } r ? $"Reason: {r.Trim()}" : "",
    }.Where(x => x.Length > 0));

    private static string RoleName(Roles roles, string id) => roles.Find(id)?.Name ?? "a role";

    /// <summary>Whether the local account named is the one this request is signed in with.</summary>
    private static bool Self(HttpContext context, string username) =>
        context.User.FindFirst("source")?.Value == SignIn.Local && string.Equals(username, context.User.Identity?.Name, StringComparison.OrdinalIgnoreCase);

    /// <summary>An OU as people read it (Lab / People), or the domain's name for the domain itself.</summary>
    private static string Place(string dn)
    {
        var parts = Ldap.Split(dn);
        var domain = parts.Where(p => p.StartsWith("DC=", StringComparison.OrdinalIgnoreCase)).ToList();
        return Ldap.Path(dn, string.Join(',', domain)) is { Length: > 0 } path ? path : string.Join('.', domain.Select(p => p[3..]));
    }

    /// <summary>What changed about a role, in words, for the activity log.</summary>
    private static string? Changes(Role before, Role after, IReadOnlyList<DeviceGroup> groups, IReadOnlyList<DevicePolicy> policies, IReadOnlyList<string> categories, IReadOnlyList<DeviceScript> scripts)
    {
        List<string> said = [];
        // Its level for every category, each category and each script of its own where that is different now.
        var scripted = categories.Select(c => (Name: c, Was: ScriptAccess.InCategory(before, c), Now: ScriptAccess.InCategory(after, c)))
            .Concat(scripts.Where(s => s.Own).Select(s => (s.Name, Was: ScriptAccess.Of(before, s), Now: ScriptAccess.Of(after, s)))).Where(x => x.Was != x.Now)
            .Select(x => $"{x.Name} from {ScriptAccess.LevelNames[x.Was]} to {ScriptAccess.LevelNames[x.Now]}").ToList();
        if (before.ScriptDefault != after.ScriptDefault)
        {
            scripted.Insert(0, $"every category from {ScriptAccess.LevelNames[before.ScriptDefault]} to {ScriptAccess.LevelNames[after.ScriptDefault]}");
        }
        if (scripted.Count > 0)
        {
            said.Add($"Scripts: {string.Join("; ", scripted)}.");
        }
        // Its level for each device policy where that is different now.
        var levelled = policies.Select(p => (p.Name, Was: Roles.PolicyLevel(before, p.Id), Now: Roles.PolicyLevel(after, p.Id))).Where(x => x.Was != x.Now)
            .Select(x => $"{x.Name} from {DevicePolicies.LevelNames[x.Was]} to {DevicePolicies.LevelNames[x.Now]}").ToList();
        if (before.NewPolicies != after.NewPolicies)
        {
            levelled.Add($"new policies from {DevicePolicies.LevelNames[before.NewPolicies]} to {DevicePolicies.LevelNames[after.NewPolicies]}");
        }
        if (levelled.Count > 0)
        {
            said.Add($"Device policies: {string.Join("; ", levelled)}.");
        }
        // Its level in each group of computers where that is different now, a group that follows another one included.
        List<string> Chain(string id) => [.. groups.Where(g => g.Id == id).SelectMany(g => g.Parent is null ? [g.Id] : new[] { g.Id, g.Parent })];
        var moved = groups.Select(g => (g.Name, Was: Roles.LevelIn(before, Chain(g.Id)), Now: Roles.LevelIn(after, Chain(g.Id)))).Where(x => x.Was != x.Now)
            .Select(x => $"{x.Name} from {DeviceGroups.LevelNames[x.Was]} to {DeviceGroups.LevelNames[x.Now]}").ToList();
        if (before.NewGroups != after.NewGroups)
        {
            moved.Add($"new groups from {DeviceGroups.LevelNames[before.NewGroups]} to {DeviceGroups.LevelNames[after.NewGroups]}");
        }
        if (moved.Count > 0)
        {
            said.Add($"Device access: {string.Join("; ", moved)}.");
        }
        if (before.Name != after.Name)
        {
            said.Add($"Renamed from {before.Name}.");
        }
        if (before.Tier != after.Tier)
        {
            said.Add($"Moved from tier {before.Tier} to tier {after.Tier}.");
        }
        static string Names(IEnumerable<string> keys) => string.Join(", ", keys.Select(Roles.PermissionName));
        var added = after.Permissions.Except(before.Permissions).ToList();
        var removed = before.Permissions.Except(after.Permissions).ToList();
        if (added.Count > 0)
        {
            said.Add($"Permissions added: {Names(added)}.");
        }
        if (removed.Count > 0)
        {
            said.Add($"Permissions removed: {Names(removed)}.");
        }
        if (before.Scope.Count != after.Scope.Count || before.Scope.Except(after.Scope, StringComparer.OrdinalIgnoreCase).Any())
        {
            said.Add(after.Scope.Count == 0 ? "Scope: all of Active Directory." : $"Scope: {string.Join(", ", after.Scope.Select(Place))}.");
        }
        if (before.Color != after.Color || before.About != after.About)
        {
            said.Add("Colour or description changed.");
        }
        return said.Count > 0 ? string.Join(" ", said) : null;
    }
}

public sealed record RoleForm(string? Name, string? About, string? Color, string? Copy = null, List<string>? Permissions = null, List<string>? Scope = null, int? Tier = null,
    Dictionary<string, int>? Levels = null, int? NewGroups = null, Dictionary<string, int>? Policies = null, int? NewPolicies = null,
    Dictionary<string, int>? ScriptCategories = null, int? ScriptDefault = null, Dictionary<string, int>? ScriptOwn = null);

/// <summary>An assignment: who, and for giving or changing it, where (OUs, none for everywhere), until when, and why.</summary>
public sealed record MemberForm(string? Kind, string? Name, string? Display = null, List<string>? Scope = null, DateTime? Ends = null, string? Reason = null);

public sealed record AccountForm(string? Username, string? Password, List<string>? Roles);

public sealed record PasswordForm(string? Password);
