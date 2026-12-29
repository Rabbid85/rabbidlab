using RabbidLab.Shared;

namespace RabbidLab.Server;

/// <summary>the nonce is 32 to 128 characters, base64 or hex</summary>
public sealed record VouchForm(string? Nonce);

/// <summary>30 in ten minutes from one address, every answer costs us a signature</summary>
public sealed class VouchLimiter(TimeProvider clock) : Limiter(30, clock, byAddress: true);

/// <summary>what the clients themselves call. People use ClientsApi</summary>
public static class CheckInApi
{
    public static void MapCheckInApi(this WebApplication app)
    {
        app.Lifetime.ApplicationStopping.Register(() => app.Services.GetRequiredService<Clients>().Flush());

        app.MapPost("/api/clients/join", (JoinForm form, HttpContext context, JoinRequests joins) => joins.Join(context, form));
        app.MapPost("/api/clients/checkin", (CheckInForm form, HttpContext context, CheckIns checkIns) => checkIns.CheckIn(context, form));
        app.MapPost("/api/clients/vouch", Vouch);
        app.MapPost("/api/clients/bye", SayBye);
        app.MapPost("/api/clients/next", NextOrder);
        app.MapPost("/api/clients/done", OrderDone);
        app.MapGet("/api/clients/lab-icon", LabIcon);
        app.MapGet("/api/clients/download", Download);
    }

    // a client whose pinned key stopped matching asks if the new one is really ours
    private static IResult Vouch(
        VouchForm form, HttpContext context, IConfiguration config, ServerIdentity identity, VouchLimiter limiter)
    {
        if (!limiter.Take(ActivityLog.Address(context)))
        {
            return Results.Json(
                new { error = "Too many requests from this address. Wait a few minutes and try again." },
                statusCode: StatusCodes.Status429TooManyRequests);
        }

        var nonce = form.Nonce?.Trim() ?? "";
        if (nonce.Length is < 32 or > 128 || ClientFiles.KeyFingerprint(config) is not { } tls)
        {
            return Results.BadRequest(new { error = "No vouch for this request." });
        }

        var (modulus, exponent) = identity.Public();
        return Results.Ok(new
        {
            modulus,
            exponent,
            tls,
            sig = identity.Sign(nonce, tls),
        });
    }

    private static IResult SayBye(HttpContext context, Clients clients)
    {
        var isKnown = ClientAuth.Credentials(context) is var (id, secret) && clients.Stopping(id, secret);
        return isKnown ? Results.Ok() : ClientAuth.Unknown();
    }

    // held open until there's an order for it
    private static async Task<IResult> NextOrder(
        HttpContext context, Clients clients, ClientCommands commands, DeviceJobs jobs, IHostApplicationLifetime life)
    {
        if (ClientAuth.Caller(context, clients) is not { } client)
        {
            return ClientAuth.Unknown();
        }

        clients.Seen(client.Id);

        // or the server takes half a minute to stop
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted, life.ApplicationStopping);
        if (client.Approved is null)
        {
            await Hold(stop.Token);
            return Results.NoContent();
        }

        // clients before 1.1.168 don't send jobs and don't know that order
        Func<bool>? hasJobs = context.Request.Query.ContainsKey("jobs") ? () => jobs.Waits(client.Id) : null;
        var order = await commands.Next(client.Id, stop.Token, hasJobs, context.Request.IsHttps);
        return order is null ? Results.NoContent() : Results.Ok(order);
    }

    private static async Task Hold(CancellationToken stop)
    {
        try
        {
            await Task.Delay(ClientCommands.Hold, stop);
        }
        catch (TaskCanceledException)
        {
            // it hung up
        }
    }

    private static IResult OrderDone(AccountAnswer answer, HttpContext context, Clients clients, ClientCommands commands)
    {
        if (ClientAuth.Caller(context, clients) is not { } client)
        {
            return ClientAuth.Unknown();
        }
        return commands.Done(client.Id, answer) ? Results.Ok() : Results.NotFound();
    }

    private static IResult LabIcon(HttpContext context, Clients clients, SettingsStore settings)
    {
        if (ClientAuth.Caller(context, clients) is null)
        {
            return ClientAuth.Unknown();
        }
        return Results.Ok(new { icon = settings.Current.LabIcon });
    }

    // no sign-in, new computers and updating clients both get it here
    private static IResult Download(HttpContext context, IConfiguration config)
    {
        if (!File.Exists(ClientFiles.Msi))
        {
            return Results.NotFound(new { error = ClientFiles.NoInstaller });
        }

        var request = context.Request;
        var name = ClientFiles.DownloadName(Product.ClientVersion, request.Scheme, request.Host, ClientFiles.KeyFingerprint(config));
        return Results.File(ClientFiles.Msi, "application/x-msi", name);
    }
}
