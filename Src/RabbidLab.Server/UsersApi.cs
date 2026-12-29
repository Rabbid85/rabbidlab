namespace RabbidLab.Server;

/// <summary>what every Active Directory and accounts endpoint goes through</summary>
public static class UsersApi
{
    /// <summary>tells the page there was more than a plain list holds</summary>
    public const string MoreHeader = "X-More";

    public static void AddUserTools(this IServiceCollection services)
    {
        services.AddSingleton<DirectoryTools>();
        services.AddSingleton<IDirectoryTools>(provider => provider.GetRequiredService<DirectoryTools>());
        services.AddSingleton<IDirectoryExtras>(provider => provider.GetRequiredService<DirectoryTools>());
        services.AddSingleton<IDirectoryActions>(provider => provider.GetRequiredService<DirectoryTools>());
        services.AddSingleton<IDirectoryUndo>(provider => provider.GetRequiredService<DirectoryTools>());
        services.AddSingleton<IGroupPolicy>(provider => provider.GetRequiredService<DirectoryTools>());
        services.AddSingleton<IServiceLogin>(provider => provider.GetRequiredService<DirectoryTools>());
        services.AddSingleton<IOffboardDirectory>(provider => provider.GetRequiredService<DirectoryTools>());
        services.AddSingleton<IServiceAccount>(provider => provider.GetRequiredService<DirectoryTools>());
        services.AddHostedService<ServiceAccountWatch>();
        services.AddSingleton<ChangeJournal>();
        services.AddSingleton<ChangeUndoer>();
        services.AddSingleton<GivenStore>();
        services.AddSingleton<GpmcSetup>();
        services.AddSingleton<IPrintServerProbe>(_ =>
            OperatingSystem.IsWindows() ? new WindowsPrintServerProbe() : new NoPrintServerProbe());
        services.AddSingleton<PrintServers>();
        services.AddSingleton<IPrinterSnmp, PrinterSnmp>();
        services.AddSingleton<PrinterDevices>();
        services.AddSingleton<ClientCommands>();
        services.AddSingleton<WindowsOrders>();
        services.AddSingleton<IAdminGroups, AdminGroups>();
        services.AddSingleton<IHomeFolders, HomeFolders>();
        services.AddSingleton<IPersonMail, PersonMail>();
        services.AddAudit();
    }

    public static void MapUsersApi(this WebApplication app)
    {
        app.MapDirectoryApi();
        app.MapWindowsAccountsApi();
        app.MapLocalAdminsApi();
    }

    internal static void SetMore(HttpContext context, bool more)
    {
        if (more)
        {
            context.Response.Headers[MoreHeader] = "true";
        }
    }

    /// <summary>whole is for pages that need a role over the entire directory, confirm asks for their password again</summary>
    internal static async Task<IResult> Try(
        HttpContext context,
        string permission,
        Func<Task<IResult>> work,
        bool change = true,
        bool whole = false,
        bool confirm = false)
    {
        if (Refuse(context, permission, change, confirm) is { } refused)
        {
            return refused;
        }

        var services = context.RequestServices;
        var caller = new Caller(Who.Of(context.User), permission, services.GetRequiredService<Roles>());
        if (whole && Permissions.Scoped.Contains(permission) && caller.Reach() is not null)
        {
            return Access.Forbidden(
                "Access denied. Your roles cover only part of Active Directory, and this action requires a role that covers the entire directory.");
        }

        // the directory tools look at this to stay inside the person's OUs
        Caller.Set(caller);
        var journal = services.GetRequiredService<ChangeJournal>();
        var note = change ? new ChangeNote(journal, permission, confirm) : null;
        ChangeNote.Set(note);
        try
        {
            var answer = await work();
            return note?.Kept is { } kept ? ChangesApi.With(context, answer, journal.Brief(context, kept)) : answer;
        }
        catch (ToolProblem e)
        {
            return Results.Json(new { error = e.Message }, statusCode: e.Status);
        }
        catch (DirectoryProblem e)
        {
            return Results.Json(new { error = e.Message }, statusCode: StatusCodes.Status503ServiceUnavailable);
        }
        catch (LdapRefused e)
        {
            return Results.BadRequest(new { error = $"Active Directory returned an error: {e.Message}." });
        }
    }

    private static IResult? Refuse(HttpContext context, string permission, bool change, bool confirm)
    {
        if (!change && !Access.Can(context, permission))
        {
            return Access.NotAllowed();
        }

        if (change && Access.RefuseUnless(context, permission) is { } refused)
        {
            return refused;
        }

        // a stolen session shouldn't be enough to take over accounts
        return confirm ? context.RequestServices.GetRequiredService<Confirmations>().Refuse(context) : null;
    }
}
