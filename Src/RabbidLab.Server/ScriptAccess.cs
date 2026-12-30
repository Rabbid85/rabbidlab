namespace RabbidLab.Server;

/// <summary>a role's level for the script library. It has one for each category, and a script in several gets the lowest of them</summary>
public static class ScriptAccess
{
    public const int None = 0;
    public const int Run = 1;
    public const int View = 2;
    public const int Edit = 3;
    public const int Delete = 4;

    public static readonly IReadOnlyList<string> LevelNames =
        ["No access", "Run", "View and run", "View, run and edit", "View, run, edit and delete"];

    private const string Prefix = "script:";

    /// <summary>a step's scripts are in one list with the permissions it needs, this is how they look there</summary>
    public static string Need(string? id) => Prefix + id;

    /// <summary>null when it's a permission</summary>
    public static string? NeedOf(string need) => need.StartsWith(Prefix, StringComparison.Ordinal) ? need[Prefix.Length..] : null;

    public static int InCategory(Role role, string category)
    {
        if (IsAdmin(role))
        {
            return Delete;
        }

        return role.ScriptCategories.TryGetValue(category, out var level) ? level : role.ScriptDefault;
    }

    public static int InCategories(Role role, IEnumerable<string> categories) =>
        categories.Select(category => InCategory(role, category)).DefaultIfEmpty(Default(role)).Min();

    /// <summary>a script with levels of its own doesn't look at its categories</summary>
    public static int Of(Role role, DeviceScript script)
    {
        if (IsAdmin(role))
        {
            return Delete;
        }

        return script.Own ? role.ScriptOwn.GetValueOrDefault(script.Id, None) : InCategories(role, script.Categories);
    }

    /// <summary>for every category that isn't set apart, also ones made later</summary>
    public static int Default(Role role) => IsAdmin(role) ? Delete : role.ScriptDefault;

    /// <summary>that's what gives a role Run scripts, nobody picks it by hand</summary>
    public static bool RunsAny(Role role) =>
        Default(role) >= Run
        || role.ScriptCategories.Values.Any(level => level >= Run)
        || role.ScriptOwn.Values.Any(level => level >= Run);

    private static bool IsAdmin(Role role) => role.Id == Roles.Admin;
}
