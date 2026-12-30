using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

/// <summary>tests with a connected service account and a pretend Active Directory</summary>
public abstract class DirectoryToolsTestsBase : AppTests
{
    protected const string Lab = "OU=Lab,DC=contoso,DC=com";
    protected const string Other = "OU=Other,DC=contoso,DC=com";
    protected readonly FakeLdap ad = new();
    protected readonly DirectoryTools tools;

    protected DirectoryToolsTestsBase()
    {
        var services = App.Services;
        tools = Own(App.Services.ToolsOn(ad.Open));
    }

    protected Task<string?> Connect(string scope = Lab) => tools.Connect(
        new SetupForm("contoso.com", "svc-existing", "right", Existing: true, null, null, scope),
        "admin",
        CancellationToken.None);

    protected static Task<ToolProblem> Refused(Func<Task> change) => Assert.ThrowsAsync<ToolProblem>(change);

    protected async Task<Who> InRole(HttpClient admin, string role, string account, string[] permissions, params string[] scope)
    {
        var id = await admin.PostAsJsonAsync("/api/roles", new { name = role, color = "#5FD4A0" }).Id();
        await admin.PostAsJsonAsync($"/api/roles/{id}", new { name = role, color = "#5FD4A0", permissions, scope }).Ok();
        await admin.PostAsJsonAsync("/api/accounts", new { username = account, password = "user password", roles = new[] { id } }).Ok();
        return new Who(SignIn.Local, account, null, []);
    }

    protected void As(Who who, string permission) => Caller.Set(new Caller(who, permission, App.Services.GetRequiredService<Roles>()));

    protected void Hire(string sam, string name, string ou, params (string, object)[] more) => ad.Add($"CN={name},{ou}",
    [
        ("objectClass", "user"),
        ("objectCategory", "person"),
        ("sAMAccountName", sam),
        ("displayName", name),
        ("userAccountControl", "512"),
        .. more,
    ]);
}
