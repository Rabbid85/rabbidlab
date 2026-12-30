namespace RabbidLab.Server;

// what roles.json holds: put in order when it's read, made again when it's gone, brought up to date when it's old
public sealed partial class Roles
{
    // from here on every change of roles.json that needs one gets a step in Upgrade
    private const int Current = 14;

    private static RolesFile Defaults() => new()
    {
        Version = Current,
        Roles =
        [
            new Role
            {
                Id = Admin,
                Name = "Administrator",
                About = "All permissions, including access management. The only tier 0 role.",
                Color = "#FF6A45",
                Tier = 0,
            },
            new Role
            {
                Id = User,
                Name = "User",
                About = "Assigned to everyone who signs in. Always tier 2.",
                Color = "#8A8FA8",
                Tier = 2,
                Permissions = [.. Permissions.Basic],
            },
        ],
    };

    private RolesFile Fresh()
    {
        var file = store.Read();
        if (file.Roles.Count == 0)
        {
            MakeAgain(file);
        }
        else if (!ReferenceEquals(file, lastRead))
        {
            Repair(file);
            if (Upgrade(file) && accounts.SetUp)
            {
                store.Save(file);
            }
            if (accounts.SetUp)
            {
                accounts.NoteRoles();
            }
        }
        lastRead = file;
        return file;
    }

    private void MakeAgain(RolesFile file)
    {
        // a lost roles.json must make nobody an administrator, only an install from before roles may
        var isFromBeforeRoles = !accounts.HasRoles && !store.Exists;
        file.Roles = FromAccounts(isFromBeforeRoles).Roles;
        file.Version = Current;
        if (!accounts.SetUp)
        {
            return;
        }

        if (!isFromBeforeRoles)
        {
            folder.Log.LogWarning("roles.json was missing or unreadable, so the built-in roles were made again from the accounts. Check who is in each role; add an administrator with --add-admin if nobody is");
        }
        Save(file);
    }

    // back then, no admins group meant everyone was an administrator
    private RolesFile FromAccounts(bool isFromBeforeRoles)
    {
        var file = Defaults();
        var now = DateTime.UtcNow;
        void Add(Role role, string kind, string name) =>
            role.Members.Add(new Member { Kind = kind, Name = name, Added = now, AddedBy = Product.Title });

        foreach (var account in accounts.List().Where(account => account.Role != User))
        {
            Add(file.Roles[0], Member.Local, account.Username);
        }
        if (accounts.Directory is not { } directory)
        {
            return file;
        }

        var adminGroup = directory.AdminGroup.Trim();
        if (adminGroup.Length > 0)
        {
            Add(file.Roles[0], Member.Group, adminGroup);
        }
        else if (isFromBeforeRoles)
        {
            Add(file.Roles[0], Member.Everyone, "ad");
        }

        var userGroup = directory.Group.Trim();
        if (userGroup.Length > 0)
        {
            Add(file.Roles[^1], Member.Group, userGroup);
        }
        else
        {
            Add(file.Roles[^1], Member.Everyone, "ad");
        }
        return file;
    }

    // whatever the file says, tier 0 is Administrator alone and User is last
    private static void Repair(RolesFile file)
    {
        var defaults = Defaults();
        var admin = file.Roles.Find(role => role.Id == Admin) ?? defaults.Roles[0];
        var user = file.Roles.Find(role => role.Id == User) ?? defaults.Roles[1];
        admin.Tier = 0;
        user.Tier = 2;

        var others = file.Roles.FindAll(role => role.Id is not (Admin or User));
        foreach (var role in others.Where(role => role.Tier is not (1 or 2)))
        {
            role.Tier = 1;
        }
        file.Roles = [admin, .. InOrder(others), user];
    }

    private static void Arrange(RolesFile file) =>
        file.Roles = [file.Roles.First(role => role.Id == Admin), .. InOrder(file.Roles), file.Roles.First(role => role.Id == User)];

    // by tier and name, without the two built-in ones
    private static IEnumerable<Role> InOrder(IEnumerable<Role> roles) => roles
        .Where(role => role.Id is not (Admin or User))
        .OrderBy(role => role.Tier)
        .ThenBy(role => role.Name, StringComparer.OrdinalIgnoreCase);

    // nobody loses anything when a permission is split or replaced
    private static bool Upgrade(RolesFile file)
    {
        if (file.Version >= Current)
        {
            return false;
        }

        foreach (var role in file.Roles)
        {
            UpgradeDirectory(role, file.Version);
            UpgradeDevices(role, file.Version);
            UpgradeLevels(role, file.Version);
            UpgradeScripts(role, file.Version);
        }
        file.Version = Current;
        return true;
    }

    private static void AddPermissions(Role role, params IEnumerable<string> permissions) =>
        role.Permissions = [.. role.Permissions.Union(permissions).Order()];

    private static bool Has(Role role, string permission) => role.Permissions.Contains(permission);

    // Edit users, groups and computers was split in four, then Group Policy came
    private static void UpgradeDirectory(Role role, int version)
    {
        if (Has(role, Permissions.AdChange))
        {
            AddPermissions(role, Permissions.WasChange);
        }
        if (version < 3)
        {
            // it's domain-wide, so only roles that see all of AD get to view it
            IReadOnlyList<string> view = Has(role, Permissions.AdView) && role.Scope.Count == 0 ? [Permissions.GpoView] : [];
            AddPermissions(role, Has(role, Permissions.AdConnect) ? Permissions.Gpo : view);
        }
        if (version < 6 && role.Id is not (Admin or User) && role.Scope.Count > 0)
        {
            MoveScopeToMembers(role);
        }
    }

    private static void MoveScopeToMembers(Role role)
    {
        foreach (var member in role.Members.Where(member => member.Scope.Count == 0))
        {
            member.Scope = [.. role.Scope];
        }
        role.Scope = [];
    }

    // installing apps, the network, new computers and fields were part of something else first
    private static void UpgradeDevices(Role role, int version)
    {
        if (version < 4 && (Has(role, Permissions.ScriptsRun) || Has(role, Permissions.ScriptsEdit)))
        {
            AddPermissions(role, Permissions.SeatsInstalls);
        }
        if (version < 5)
        {
            AddPermissions(role, Has(role, Permissions.SeatsView) ? [Permissions.NetworkView] : []);
            AddPermissions(role,
                Has(role, Permissions.SeatsSettings) ? [Permissions.NetworkView, Permissions.NetworkScan, Permissions.NetworkSettings] : []);
        }
        if (version < 7)
        {
            AddPermissions(role, Has(role, Permissions.SeatsView) || Has(role, Permissions.SeatsApprove) ? [Permissions.SeatsNew] : []);
            AddPermissions(role,
                Has(role, Permissions.SeatsRemove) ? [Permissions.SeatsNew, Permissions.SeatsReject, Permissions.SeatsDecommission] : []);
        }
        if (version < 8 && Has(role, Permissions.SeatsSettings))
        {
            AddPermissions(role, Permissions.SeatsFields, Permissions.SeatsFieldsManage);
        }
    }

    // levels in groups and for policies replaced the tiers of computers and the device settings
    private static void UpgradeLevels(Role role, int version)
    {
        if (version < 9 && role.Permissions.Remove("seats.tiers"))
        {
            role.Permissions = [.. role.Permissions.Append(Permissions.SeatsGroups).Order()];
        }
        if (version < 9 && role.Id != Admin)
        {
            role.Levels = new()
            {
                [DeviceGroups.Servers] = DeviceGroups.View,
                [DeviceGroups.WasTierOne] = role.Tier <= 1 ? DeviceGroups.Remove : DeviceGroups.View,
                [DeviceGroups.Workstations] = DeviceGroups.Remove,
            };
            role.NewGroups = DeviceGroups.None;
        }
        if (version < 10 && role.Id != Admin && Has(role, Permissions.SeatsSettings))
        {
            role.NewPolicies = DevicePolicies.Edit;
        }
    }

    // jobs came out of workflows, panic mode went, and running scripts comes from levels
    private static void UpgradeScripts(Role role, int version)
    {
        if (version < 12 && Has(role, Permissions.Workflows))
        {
            AddPermissions(role, Permissions.JobsView, Permissions.JobsManage);
        }
        if (version < 13)
        {
            role.Permissions.Remove("access.panic");
        }
        if (version < 14 && role.Id != Admin)
        {
            role.ScriptDefault = ScriptLevelBefore(role);
        }
        role.Permissions.Remove(Permissions.ScriptsRun);
    }

    private static int ScriptLevelBefore(Role role)
    {
        if (Has(role, Permissions.ScriptsEdit))
        {
            return ScriptAccess.Delete;
        }
        return Has(role, Permissions.ScriptsRun) ? ScriptAccess.Run : role.ScriptDefault;
    }
}
