namespace RabbidLab.Server;

// levels for the script library (ScriptAccess.cs says how they work)
public sealed partial class Roles
{
    private const string WrongScriptLevel = "Select a level from No access to View, run, edit and delete.";

    /// <summary>one role has to have both the script and the group</summary>
    public bool RunsScript(Who who, DeviceScript script, IReadOnlyList<string> chain) =>
        ReadMine(who, mine => mine.Any(role => ScriptAccess.Of(role, script) >= ScriptAccess.Run
            && LevelIn(role, chain) >= DeviceGroups.Run));

    /// <summary>their highest level for a script. At None they don't get to know of it</summary>
    public int ScriptBest(Who who, DeviceScript script) => ReadMine(who, mine => ScriptTop(mine, script));

    /// <summary>their highest level for a category, null is every category</summary>
    public int CategoryBest(Who who, string? category) => ReadMine(who, mine => CategoryTop(mine, category));

    private static int ScriptTop(IEnumerable<Role> roles, DeviceScript script) => Highest(roles, role => ScriptAccess.Of(role, script));

    private static int CategoryTop(IEnumerable<Role> roles, string? category) =>
        Highest(roles, role => category is null ? ScriptAccess.Default(role) : ScriptAccess.InCategory(role, category));

    private static bool RaisesScripts(Role role, RoleForm form, LevelTargets targets)
    {
        if (!form.SetsScripts)
        {
            return false;
        }

        var next = WithScriptLevels(role, form, targets.Scripts);
        return next.ScriptDefault > role.ScriptDefault
            || targets.Categories.Any(category => ScriptAccess.InCategory(next, category) > ScriptAccess.InCategory(role, category))
            || targets.Scripts.Any(script => ScriptAccess.Of(next, script) > ScriptAccess.Of(role, script));
    }

    private static Role WithScriptLevels(Role role, RoleForm form, IReadOnlyList<DeviceScript> scripts)
    {
        var next = new Role
        {
            Id = role.Id,
            ScriptCategories = new(form.ScriptCategories ?? role.ScriptCategories),
            ScriptDefault = form.ScriptDefault ?? role.ScriptDefault,
            ScriptOwn = new(role.ScriptOwn),
        };
        if (form.ScriptOwn is { } own)
        {
            // one that wasn't sent stays as it was
            next.ScriptOwn = scripts.Where(script => script.Own)
                .ToDictionary(script => script.Id,
                    script => own.TryGetValue(script.Id, out var level) ? level : role.ScriptOwn.GetValueOrDefault(script.Id));
        }
        return next;
    }

    private static string? SetScriptLevels(Role role, RoleForm form, List<Role> maker, LevelTargets targets)
    {
        if (!form.SetsScripts)
        {
            return null;
        }

        var next = WithScriptLevels(role, form, targets.Scripts);
        if (ScriptProblem(role, next, maker, targets) is { } problem)
        {
            return problem;
        }

        role.ScriptCategories = next.ScriptCategories;
        role.ScriptDefault = next.ScriptDefault;
        role.ScriptOwn = next.ScriptOwn;
        return null;
    }

    private static string? ScriptProblem(Role role, Role next, List<Role> maker, LevelTargets targets)
    {
        if (next.ScriptCategories.Keys.Any(category => !targets.Categories.Contains(category)))
        {
            return "One of the script categories no longer exists. Open the role again.";
        }
        if (next.ScriptCategories.Values.Append(next.ScriptDefault).Concat(next.ScriptOwn.Values).Any(level => !IsScriptLevel(level)))
        {
            return WrongScriptLevel;
        }

        var top = CategoryTop(maker, null);
        if (IsBeyond(top, role.ScriptDefault, next.ScriptDefault))
        {
            return $"You can set the level for every category only up to your own roles' level for every category ({ScriptAccess.LevelNames[top]}).";
        }
        foreach (var category in targets.Categories)
        {
            top = CategoryTop(maker, category);
            if (IsBeyond(top, ScriptAccess.InCategory(role, category), ScriptAccess.InCategory(next, category)))
            {
                return BeyondScript(category, top);
            }
        }
        foreach (var script in targets.Scripts.Where(script => script.Own))
        {
            top = ScriptTop(maker, script);
            if (IsBeyond(top, ScriptAccess.Of(role, script), ScriptAccess.Of(next, script)))
            {
                return BeyondScript(script.Name, top);
            }
        }
        return null;
    }

    private static bool IsScriptLevel(int level) => level is >= ScriptAccess.None and <= ScriptAccess.Delete;

    private static string BeyondScript(string name, int top) =>
        $"You can set a level for {name} only up to your own roles' level for it ({ScriptAccess.LevelNames[top]}).";

    /// <summary>a script gets its own levels, and starts with what its categories gave each role</summary>
    public void GiveOwn(DeviceScript script)
    {
        lock (store.Gate)
        {
            var file = Fresh();
            foreach (var role in file.Roles.Where(role => role.Id != Admin))
            {
                role.ScriptOwn[script.Id] = ScriptAccess.InCategories(role, script.Categories);
            }
            Save(file);
        }
    }

    /// <summary>can they put a script back to its categories. Raises means some role gets more, that wants Confirm it's you</summary>
    public (string? Problem, bool Raises) Back(DeviceScript script, Who by) => Read<(string?, bool)>(file =>
    {
        var top = ScriptTop(Mine(file, by), script);
        var raises = false;
        foreach (var role in file.Roles.Where(role => role.Id != Admin))
        {
            var before = ScriptAccess.Of(role, script);
            var after = ScriptAccess.InCategories(role, script.Categories);
            if (before == after)
            {
                continue;
            }
            if (!Manages(file, by, role) || top < Math.Max(before, after))
            {
                return ($"Going back to its categories changes {role.Name}'s level for {script.Name}, which your roles cannot change.", false);
            }
            raises |= after > before;
        }
        return (null, raises);
    });

    /// <summary>deleted, or back to its categories: its own levels leave every role</summary>
    public void ForgetScript(string id) => RemoveFromAll(role => role.ScriptOwn.Remove(id));

    /// <summary>one role's level for a script that has its own, null means it's set</summary>
    public string? SetOwn(string id, DeviceScript script, int level, Who by) => Edit(id, (file, role) =>
    {
        if (role.Id == Admin)
        {
            return "The Administrator role always views, runs, edits and deletes every script.";
        }
        if (!script.Own)
        {
            return $"{script.Name} follows its categories. Give it levels of its own first.";
        }
        if (OutOfReach(file, by, role, "change this role") is { } refused)
        {
            return refused;
        }
        if (!IsScriptLevel(level))
        {
            return WrongScriptLevel;
        }

        // also when nothing changes, a level above theirs isn't theirs to set
        var top = ScriptTop(Mine(file, by), script);
        if (top < Math.Max(level, ScriptAccess.Of(role, script)))
        {
            return BeyondScript(script.Name, top);
        }

        role.ScriptOwn[script.Id] = level;
        return null;
    });
}
