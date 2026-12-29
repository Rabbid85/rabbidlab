using System.Globalization;
using RabbidLab.Shared;

namespace RabbidLab.Server;

/// <summary>screens count from 0, left to right, no User means whoever is signed in</summary>
public sealed record ScreenForm(int Screen = 0, string? User = null);

/// <summary>Screenshot on the Tools tab, the user sees a note and nothing is kept</summary>
public static class ScreenApi
{
    public static void MapScreenApi(this WebApplication app) =>
        app.MapPost("/api/clients/{id}/tools/screen", Take);

    private static async Task<IResult> Take(string id, ScreenForm form, HttpContext context, Tools tools)
    {
        const string action = "tools.screen";

        var user = form.User?.Trim() is { Length: > 0 and <= 256 } typed ? typed : null;
        var screen = Math.Clamp(form.Screen, 0, 15);
        var order = new AccountOrder
        {
            Action = AccountOrder.Screen,
            Space = screen.ToString(CultureInfo.InvariantCulture),
            FullName = user,
            Description = "note",
        };

        var computer = tools.On(id, context, Tool.Screen);
        var (answer, refused) = await computer.Change(order, why =>
            computer.LogFailure(action, $"Could not take a screenshot of {computer.Name}", why));
        if (refused is not null)
        {
            return refused;
        }

        var whose = user ?? computer.Client.User?.Split(',')[0].Trim() ?? "whoever is signed in";
        computer.Log(action, $"Took a screenshot of {computer.Name}", $"Screen {screen + 1} of {whose}");
        computer.Note("Screenshot taken", $"Screen {screen + 1} of {whose}.");

        // how many screens|which one|width|height
        var sizes = (answer!.State ?? "").Split('|').Select(part => Tools.Number(part) ?? 0).ToList();
        return Results.Ok(new
        {
            picture = answer.Detail ?? "",
            screens = sizes.ElementAtOrDefault(0),
            screen = sizes.ElementAtOrDefault(1),
            width = sizes.ElementAtOrDefault(2),
            height = sizes.ElementAtOrDefault(3),
            at = DateTimeOffset.UtcNow,
            whose,
        });
    }
}
