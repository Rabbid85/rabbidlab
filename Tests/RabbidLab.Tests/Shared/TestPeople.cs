namespace RabbidLab.Tests;

/// <summary>people and what they may do</summary>
internal static class TestPeople
{
    private const string Color = "#5FD4A0";

    /// <summary>the highest level on every computer</summary>
    public static Dictionary<string, int> Everywhere => new() { ["servers"] = 4, ["workstations"] = 4 };

    /// <summary>the highest level on workstations, servers are only shown</summary>
    public static Dictionary<string, int> WorkstationsOnly => new() { ["servers"] = 1, ["workstations"] = 4 };

    public static Task<string> AddRole(this HttpClient admin, string name) =>
        admin.PostAsJsonAsync("/api/roles", new { name, color = Color }).Id();

    public static Task<string> AddRole(this HttpClient admin, string name, params string[] permissions) =>
        admin.AddRole(name, Everywhere, permissions);

    public static async Task<string> AddRole(
        this HttpClient admin,
        string name,
        Dictionary<string, int> levels,
        string[] permissions,
        int tier = 1)
    {
        var role = await admin.AddRole(name);
        await admin.PostAsJsonAsync($"/api/roles/{role}", new { name, color = Color, tier, permissions, levels }).Ok();
        return role;
    }

    /// <summary>somebody new with these roles, signed in and confirmed</summary>
    public static async Task<HttpClient> AddPerson(this HttpClient admin, string name, params string[] roles)
    {
        var password = $"{name} password";
        await admin.PostAsJsonAsync("/api/accounts", new { username = name, password, roles }).Ok();
        return await TestApp.Of(admin)!.SignedIn(name, password);
    }

    /// <summary>somebody new who can do only this, on every computer</summary>
    public static async Task<HttpClient> AddPersonWith(this HttpClient admin, string name, params string[] permissions) =>
        await admin.AddPerson(name, await admin.AddRole($"{name}s", permissions));
}
