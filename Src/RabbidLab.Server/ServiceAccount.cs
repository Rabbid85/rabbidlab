namespace RabbidLab.Server;

/// <summary>State is ok, rejected, locked or disabled</summary>
public sealed record ServiceHealth(string State, string? Text, DateTime At);

/// <summary>what Test sign-in found, Ous is how many it could see</summary>
public sealed record SignInTest(string Account, bool DomainAdmin, int Ous);

/// <summary>a domain admin to fix it with, or the new password when it isn't our account</summary>
public sealed record RepairForm(string? Username, string? Password, string? AccountPassword);

public interface IServiceAccount
{
    /// <summary>from the last test, null before the first one</summary>
    ServiceHealth? Health { get; }

    /// <summary>only a test, nothing is saved</summary>
    Task<SignInTest> TestSignIn(SetupForm form, CancellationToken stop);

    /// <summary>keeps the last answer when no domain controller is up</summary>
    Task<ServiceHealth?> Check(CancellationToken stop);

    Task<ServiceHealth> Repair(RepairForm form, CancellationToken stop);

    /// <summary>gives back when the next change is due</summary>
    Task<DateTime> ChangePassword(CancellationToken stop);

    bool PasswordDue(DateTime now);
}

public static class ServiceAccountApi
{
    public static void MapServiceAccountApi(this WebApplication app)
    {
        app.MapPost("/api/ad/test", (SetupForm form, HttpContext context, IServiceAccount account) =>
            UsersApi.Try(context, Permissions.AdConnect, async () =>
                Results.Ok(await account.TestSignIn(form, context.RequestAborted)), change: false));

        app.MapPost("/api/ad/service/test", (HttpContext context, IServiceAccount account, IDirectoryTools tools) =>
            UsersApi.Try(context, Permissions.AdConnect, async () =>
            {
                var health = await account.Check(context.RequestAborted);
                return Results.Ok(new { health, state = tools.State() });
            }, change: false));

        app.MapPost("/api/ad/service/repair", (
            RepairForm form,
            HttpContext context,
            IServiceAccount account,
            IDirectoryTools tools,
            ActivityLog log) =>
            UsersApi.Try(context, Permissions.AdConnect, async () =>
            {
                var problem = account.Health?.State;
                var health = await account.Repair(form, context.RequestAborted);
                var title = DescribeRepair(problem, tools.State()?.Account);
                log.Record(context, "users", "ad.service.repair", title, health.State == "ok" ? "ok" : "warning", health.Text);
                return Results.Ok(new { health, state = tools.State() });
            }, confirm: true));

        app.MapPost("/api/ad/service/password", (HttpContext context, IServiceAccount account, IDirectoryTools tools, ActivityLog log) =>
            UsersApi.Try(context, Permissions.AdConnect, async () =>
            {
                var next = await account.ChangePassword(context.RequestAborted);
                log.Record(context, "users", "ad.service.password", $"Changed the AD service account password for {tools.State()?.Account}");
                return Results.Ok(new { next, state = tools.State() });
            }, confirm: true));
    }

    private static string DescribeRepair(string? problem, string? account) => problem switch
    {
        "locked" => $"Unlocked the AD service account {account}",
        "disabled" => $"Enabled the AD service account {account}",
        _ => $"Repaired the AD service account {account} with a new password",
    };
}
