using System.Text.Json;

namespace RabbidLab.Server;

/// <summary>--add-bot: adds a bot from a command prompt on the server, for an administrator there. The token is typed or piped in, so it is never on a command line.</summary>
public static class BotCommandLine
{
    private sealed record Waiting(string Platform, string Token);

    // In the data folder, which only administrators and the service can open. The running server takes it away again.
    private static string Handover(DataFolder folder) => Path.Combine(folder.Path, "bot-add.json");

    /// <summary>--add-bot [discord or slack]. Returns the exit code, or null to start normally.</summary>
    public static int? AddBotCommand(this WebApplication app, string[] args)
    {
        var at = Array.IndexOf(args, "--add-bot");
        if (at < 0)
        {
            return null;
        }
        var platform = at + 1 < args.Length ? args[at + 1].ToLowerInvariant() : Bots.Discord;
        if (platform is not (Bots.Discord or Bots.Slack))
        {
            Console.Error.WriteLine("Specify discord or slack: --add-bot discord");
            return 1;
        }
        if (!Console.IsInputRedirected)
        {
            Console.Write("Paste the bot token and press Enter: ");
        }
        var token = Console.ReadLine()?.Trim();
        if (string.IsNullOrEmpty(token))
        {
            Console.Error.WriteLine("No token was given.");
            return 1;
        }
        var file = Handover(app.Services.GetRequiredService<DataFolder>());
        try
        {
            // Under another name first, so the server never reads half of it.
            File.WriteAllText(file + ".tmp", JsonSerializer.Serialize(new Waiting(platform, token)));
            File.Move(file + ".tmp", file, overwrite: true);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException)
        {
            Console.Error.WriteLine($"The token could not be handed over: {e.Message} Run this as an administrator.");
            return 1;
        }
        // The service encrypts with keys only it has, so it does the adding.
        for (var i = 0; i < 90; i++)
        {
            if (!File.Exists(file))
            {
                Console.WriteLine($"{Product.Name} has the token. The bot is under Bots, or the activity log says why it is not.");
                return 0;
            }
            Thread.Sleep(500);
        }
        File.Delete(file);
        Console.Error.WriteLine($"{Product.Name} is not running, so the bot was not added.");
        return 1;
    }

    /// <summary>Adds the bot that is waiting, if one is.</summary>
    public static async Task Take(DataFolder folder, Bots bots, ActivityLog activity, CancellationToken stop)
    {
        var file = Handover(folder);
        if (!File.Exists(file))
        {
            return;
        }
        Waiting? waiting;
        try
        {
            waiting = JsonSerializer.Deserialize<Waiting>(await File.ReadAllTextAsync(file, stop));
        }
        catch (JsonException)
        {
            waiting = null;
        }
        File.Delete(file);
        if (waiting is null)
        {
            return;
        }
        try
        {
            var bot = await bots.Add(waiting.Platform, waiting.Token, null, null, null, "Command line", stop);
            activity.Record("Command line", null, "bots", "bots.add", $"Added the bot {bot.Name}", "ok");
        }
        catch (BotProblem e)
        {
            activity.Record("Command line", null, "bots", "bots.add", "A bot could not be added", "failed", e.Message);
        }
    }
}
