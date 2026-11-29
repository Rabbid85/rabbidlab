using System.Globalization;
using RabbidLab.Shared;

namespace RabbidLab.Server;

/// <summary>
/// The Screenshot tool on a computer in Devices (the client's Screenshot.cs): a picture of one screen of whoever is signed
/// in, taken in their session and sent straight back; nothing is kept on the computer or here. Seeing someone's screen is
/// private, so each one takes a fresh confirmation, the person sees a note that IT took one, and it is recorded.
/// </summary>
public static class ScreenApi
{
    public static void MapScreenApi(this WebApplication app)
    {
        app.MapPost("/api/clients/{id}/tools/screen", async (string id, ScreenForm form, HttpContext context, Clients clients, ClientCommands commands, ActivityLog log, DeviceActivity activity) =>
        {
            var user = form.User?.Trim() is { Length: > 0 and <= 256 } named ? named : null;
            var screen = Math.Clamp(form.Screen, 0, 15);
            var order = new AccountOrder { Action = AccountOrder.Screen, Space = screen.ToString(CultureInfo.InvariantCulture), FullName = user, Description = "note" };
            var (c, answer, refused) = await ToolsApi.Ask(context, id, Permissions.Screen, true, order, clients, commands,
                why => log.Record(context, "clients", "tools.screen", $"Could not take a screenshot of {why.Computer}", "failed", why.Why), ToolsApi.MoreFrom);
            if (refused is not null)
            {
                return refused;
            }
            // count|index|width|height, of the screens on the computer and the one taken.
            var about = (answer!.State ?? "").Split('|').Select(t => int.TryParse(t, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : 0).ToArray();
            var whose = user ?? c!.User?.Split(',')[0].Trim() ?? "whoever is signed in";
            log.Record(context, "clients", "tools.screen", $"Took a screenshot of {c!.Computer}", "ok", $"Screen {screen + 1} of {whose}");
            activity.Note(c.Id, DeviceActivity.Task, "Screenshot taken", $"Screen {screen + 1} of {whose}.", ToolsApi.By(context));
            return Results.Ok(new
            {
                picture = answer.Detail ?? "", screens = about.ElementAtOrDefault(0), screen = about.ElementAtOrDefault(1), width = about.ElementAtOrDefault(2), height = about.ElementAtOrDefault(3),
                at = DateTimeOffset.UtcNow, whose,
            });
        });
    }
}

/// <summary>Which screen, from 0, left to right, and whose (DOMAIN\name; whoever is signed in when empty).</summary>
public sealed record ScreenForm(int Screen = 0, string? User = null);
