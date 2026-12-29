namespace RabbidLab.Server;

/// <summary>Which library scripts a role may use. A script is in one or more categories, and a role has a level for every category (its default) and for each category set apart from it.
/// A script in several categories gets the lowest of them: a role needs every one. A script with levels of its own has a level for each role instead, kept on the role (Role.ScriptOwn).</summary>
public static class ScriptAccess
{
    public const int None = 0;
    public const int Run = 1;
    public const int View = 2;
    public const int Edit = 3;
    public const int Delete = 4;

    public static readonly IReadOnlyList<string> LevelNames = ["No access", "Run", "View and run", "View, run and edit", "View, run, edit and delete"];

    private const string Prefix = "script:";

    /// <summary>What a step that runs a library script needs in a group, beside its permissions: that script at Run or more (DeviceAccess.Works).</summary>
    public static string Need(string? id) => Prefix + id;

    /// <summary>The script a need is for, or null when it is a permission.</summary>
    public static string? NeedOf(string need) => need.StartsWith(Prefix, StringComparison.Ordinal) ? need[Prefix.Length..] : null;

    /// <summary>A role's level for the scripts in a category: its own for that category, else its default.</summary>
    public static int InCategory(Role r, string category) => r.Id == Roles.Admin ? Delete : r.ScriptCategories.TryGetValue(category, out var level) ? level : r.ScriptDefault;

    /// <summary>A role's level for a script in these categories: the lowest of them.</summary>
    public static int InCategories(Role r, IEnumerable<string> categories) => r.Id == Roles.Admin ? Delete : categories.Select(c => InCategory(r, c)).DefaultIfEmpty(r.ScriptDefault).Min();

    /// <summary>A role's level for a script: its own level for it, when the script has levels of its own, else what its categories give.</summary>
    public static int Of(Role r, DeviceScript s) => r.Id == Roles.Admin ? Delete : s.Own ? r.ScriptOwn.GetValueOrDefault(s.Id, None) : InCategories(r, s.Categories);

    /// <summary>A role's level for every category not set apart, which is also what a category made later starts with.</summary>
    public static int Default(Role r) => r.Id == Roles.Admin ? Delete : r.ScriptDefault;

    /// <summary>Whether a role runs any library script: then it has Run scripts (Permissions.ScriptsRun), which is never given by hand.</summary>
    public static bool RunsAny(Role r) => r.Id == Roles.Admin || r.ScriptDefault >= Run || r.ScriptCategories.Values.Any(l => l >= Run) || r.ScriptOwn.Values.Any(l => l >= Run);
}
