using System.Text.Json;

namespace RabbidLab.Server;

/// <summary>What panic.json holds: whether panic mode is on, and who turned it on or off last and when.</summary>
public sealed class PanicState
{
    public bool On { get; set; }
    public DateTime? At { get; set; }
    public string? By { get; set; }
}

/// <summary>Panic mode: nobody signs in or works from another computer and nothing is sent to any computer, until it is turned off on the server itself or with --panic off. Kept in panic.json, so a restart keeps it and the command line reaches a running server.</summary>
public sealed class Panic(DataFolder folder, TimeProvider clock)
{
    /// <summary>All another computer is told while it is on.</summary>
    public const string Away = "Sign-in is turned off. Ask your administrator.";

    /// <summary>What a change or an order is answered with on the server itself.</summary>
    public const string Held = "Panic mode is on. Nothing can be changed or sent to a computer until it is turned off.";

    /// <summary>What turning it on asks to be typed.</summary>
    public const string Word = "PANIC";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private readonly JsonFile<PanicState> file = folder.Json<PanicState>("panic.json", Json, watch: true);

    public bool On => file.Read().On;

    /// <summary>Whether it is on, and who turned it on or off last and when.</summary>
    public PanicState Now => file.Read();

    public void Set(bool on, string by) => file.Save(new PanicState { On = on, At = clock.GetUtcNow().UtcDateTime, By = by });

    /// <summary>What may still be asked on the server itself while it is on, besides reading: signing in and out, confirming who it is, and turning it off.</summary>
    public static bool Lets(PathString path) =>
        path.StartsWithSegments("/api/signin") || path == "/api/signout" || path == "/api/confirm" || path == "/api/panic/off";
}

public static class PanicApi
{
    public static void MapPanicApi(this WebApplication app)
    {
        // Whether it is on, since when and by whom, and what this person may do about it from this computer.
        app.MapGet("/api/panic", (HttpContext context, Panic panic) =>
        {
            var s = panic.Now;
            return Results.Ok(new { on = s.On, at = s.On ? s.At : null, by = s.On ? s.By : null, here = AtServer.Here(context), can = Access.Can(context, Permissions.AccessPanic) });
        });

        // On: every session ends, this one too, and what waits for a computer is cancelled.
        app.MapPost("/api/panic", (PanicForm form, HttpContext context, Panic panic, Confirmations confirm, Sessions sessions, DeviceJobs jobs, ActivityLog log) =>
        {
            if ((Access.RefuseUnless(context, Permissions.AccessPanic) ?? confirm.Refuse(context)) is { } refused)
            {
                return refused;
            }
            if (!string.Equals(form.Typed?.Trim(), Panic.Word, StringComparison.OrdinalIgnoreCase))
            {
                return Results.BadRequest(new { error = $"Type {Panic.Word} to turn on panic mode." });
            }
            panic.Set(true, context.User.Identity?.Name ?? "");
            var cancelled = jobs.CancelWaiting("Panic mode was turned on.");
            var ended = sessions.All().Count(s => sessions.End(s.Id));
            log.Record(context, "access", "panic.on", "Turned on panic mode", "ok", $"{ended} session{(ended == 1 ? "" : "s")} ended, {cancelled} waiting job{(cancelled == 1 ? "" : "s")} cancelled");
            return Results.Ok(new { on = true });
        });

        // Off: on the server itself only, by someone who may, with their password and code.
        app.MapPost("/api/panic/off", (HttpContext context, Panic panic, Confirmations confirm, ActivityLog log) =>
        {
            if (!AtServer.Here(context))
            {
                return Results.Json(new { error = "Panic mode is turned off on the server itself." }, statusCode: StatusCodes.Status403Forbidden);
            }
            if ((Access.RefuseUnless(context, Permissions.AccessPanic) ?? confirm.Refuse(context)) is { } refused)
            {
                return refused;
            }
            if (panic.On)
            {
                panic.Set(false, context.User.Identity?.Name ?? "");
                log.Record(context, "access", "panic.off", "Turned off panic mode");
            }
            return Results.Ok(new { on = false });
        });
    }

    /// <summary>--panic off: turns panic mode off from the server's command line, for when nobody can reach the console there. Run on the Rabbid Lab machine as admin. Returns the exit code, or null to start normally.</summary>
    public static int? PanicCommand(this WebApplication app, string[] args)
    {
        var at = Array.IndexOf(args, "--panic");
        if (at < 0)
        {
            return null;
        }
        if (at + 1 >= args.Length || args[at + 1] != "off")
        {
            Console.Error.WriteLine("Specify off: --panic off");
            return 1;
        }
        var panic = app.Services.GetRequiredService<Panic>();
        if (!panic.On)
        {
            Console.WriteLine("Panic mode is not on.");
            return 0;
        }
        // Writes the file; the running server reads it again within a second.
        panic.Set(false, "the command line");
        app.Services.GetRequiredService<ActivityLog>().Record("", null, "access", "panic.off", "Turned off panic mode from the command line", "ok");
        Console.WriteLine($"Panic mode is off. People can sign in to {Product.Name} again.");
        return 0;
    }
}

/// <summary>Turning panic mode on: the word typed to mean it.</summary>
public sealed record PanicForm(string? Typed);
