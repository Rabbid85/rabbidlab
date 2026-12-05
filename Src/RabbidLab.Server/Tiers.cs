namespace RabbidLab.Server;

/// <summary>
/// Which computers someone may work on. Every computer is in a tier: a Windows Server starts in tier 0 and everything
/// else in tier 2, and whoever may change tiers can put a computer in another one by hand. A role works on computers in
/// its own tier and the tiers below it (a higher number), so a permission reaches a computer only through a role that
/// allows it and is in the computer's tier or a higher one. Seeing a computer is not working on it.
/// </summary>
public static class Tiers
{
    public const int Lowest = 2;
    public const int MostReason = 120;

    /// <summary>The permissions that work on a computer. The page is told the tier each reaches for whoever is signed in.</summary>
    public static readonly IReadOnlyList<string> Working =
    [
        Permissions.SeatsActions, Permissions.SeatsInstalls, Permissions.ScriptsRun, Permissions.ScriptsEdit, Permissions.Workflows, Permissions.SeatsWmi, Permissions.SeatsRemove,
        Permissions.SeatsTiers, Permissions.WindowsCreate, Permissions.WindowsChange, Permissions.WindowsDelete, Permissions.Processes, Permissions.Services, Permissions.Shell, Permissions.Events,
        Permissions.Files, Permissions.Registry, Permissions.Drives, Permissions.Screen, Permissions.SeatsBlock,
    ];

    /// <summary>The tier a computer gets by itself: 0 for a Windows Server, 2 for everything else.</summary>
    public static int Auto(Client c) => c.Os?.Contains("Server", StringComparison.OrdinalIgnoreCase) == true ? 0 : Lowest;

    public static int Of(Client c) => c.Tier is >= 0 and <= Lowest ? c.Tier.Value : Auto(c);

    /// <summary>Whether someone's roles let this permission work on a computer.</summary>
    public static bool Can(HttpContext context, string permission, Client c) => Mine(context, permission) is { } mine && mine <= Of(c);

    /// <summary>The highest tier this permission reaches for whoever is asking, or null when no role of theirs allows it.</summary>
    public static int? Mine(HttpContext context, string permission) => context.RequestServices.GetRequiredService<Roles>().Tier(Who.Of(context.User), permission);

    /// <summary>The answer to send when the permission doesn't reach every one of these computers, or null when it does.</summary>
    public static IResult? Refuse(HttpContext context, string permission, IEnumerable<Client> on)
    {
        var no = on.Where(c => !Can(context, permission, c)).ToList();
        return no.Count == 0 ? null : Results.Json(new { error = Why(no) }, statusCode: StatusCodes.Status403Forbidden);
    }

    public static string Why(IReadOnlyList<Client> no) => no.Count == 1
        ? $"Your roles cannot work on {no[0].Computer}. It is in tier {Of(no[0])}, and a role works only on computers in its own tier and the tiers below it."
        : $"Your roles cannot work on {string.Join(", ", no.Take(3).Select(c => c.Computer))}{(no.Count > 3 ? $" and {no.Count - 3} more" : "")}. They are in a higher tier than your roles.";

    public static void MapTiersApi(this WebApplication app)
    {
        // Puts computers in a tier by hand; with no tier, back in the one each gets by itself. It decides who can run code
        // on them, so it takes a fresh confirmation of who's asking, and someone moves a computer only between the tiers
        // their own roles work on.
        app.MapPost("/api/clients/tier", (TierForm form, HttpContext context, Clients clients, Confirmations confirm, ActivityLog log, DeviceActivity activity) =>
        {
            if ((Access.RefuseUnless(context, Permissions.SeatsTiers) ?? confirm.Refuse(context)) is { } refused)
            {
                return refused;
            }
            if (form.Tier is < 0 or > Lowest)
            {
                return Results.BadRequest(new { error = "Select tier 0, 1 or 2." });
            }
            var why = form.Reason?.Trim() is { Length: > 0 } text ? text : null;
            if (why is { Length: > MostReason })
            {
                return Results.BadRequest(new { error = $"The reason can be up to {MostReason} characters." });
            }
            List<Client> on = [.. (form.Clients ?? []).Distinct().Select(clients.Find).OfType<Client>()];
            if (on.Count == 0)
            {
                return Results.BadRequest(new { error = "Select at least one computer." });
            }
            var mine = Mine(context, Permissions.SeatsTiers) ?? Lowest + 1;
            if (on.FirstOrDefault(c => mine > Of(c) || mine > (form.Tier ?? Auto(c))) is { } above)
            {
                return Results.Json(new
                {
                    error = mine > Of(above) ? Why([above])
                        : $"Your roles work in tier {mine}{(mine < Lowest ? " and below" : "")}, so you cannot put {above.Computer} in tier {form.Tier ?? Auto(above)}.",
                }, statusCode: StatusCodes.Status403Forbidden);
            }
            var by = context.User.FindFirst("name")?.Value ?? ActivityLog.Who(context);
            List<Client> moved = [];
            foreach (var c in on)
            {
                var (was, to) = (Of(c), form.Tier ?? Auto(c));
                // Back where it would be anyway, with nothing to say why: it follows the rule again.
                var hand = form.Tier is not null && (to != Auto(c) || why is not null);
                if (was == to && hand == (c.Tier is not null) && c.TierWhy == (hand ? why : null))
                {
                    continue;
                }
                clients.SetTier(c.Id, hand ? to : null, by, why);
                moved.Add(c);
                log.Record(context, "clients", "client.tier", was == to ? $"Changed why {c.Computer} is in tier {to}" : $"Moved {c.Computer} from tier {was} to tier {to}", "ok", why is null ? null : $"Reason: {why}");
                if (c.Approved is not null)
                {
                    activity.Note(c.Id, DeviceActivity.Task, was == to ? "Tier reason changed" : "Tier changed", $"{(was == to ? $"Tier {to}." : $"From tier {was} to tier {to}.")}{(why is null ? "" : $" {why}")}", by);
                }
            }
            return Results.Ok(new { moved = moved.Count });
        });
    }
}

/// <summary>Which computers, the tier (none for the one each gets by itself) and why.</summary>
public sealed record TierForm(List<string>? Clients, int? Tier, string? Reason);
