using System.Text.Json;

namespace RabbidLab.Server;

/// <summary>--add-bot: an administrator on the server adds a bot. The token is typed or piped in, never on a command line</summary>
public static class BotCommandLine
{
    private const string By = "Command line";
    private const int MostLooks = 90;
    private static readonly TimeSpan LookAgain = TimeSpan.FromMilliseconds(500);

    private sealed record WaitingBot(string Platform, string Token);

    // only administrators and the service can open the data folder
    private static string HandoverFile(DataFolder folder) => Path.Combine(folder.Path, "bot-add.json");

    /// <summary>gives back the exit code, or null to start normally</summary>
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
            return Fail("Specify discord or slack: --add-bot discord");
        }

        if (!Console.IsInputRedirected)
        {
            Console.Write("Paste the bot token and press Enter: ");
        }
        if (PlainText.Trimmed(Console.ReadLine()) is not { } token)
        {
            return Fail("No token was given.");
        }

        var file = HandoverFile(app.Services.GetRequiredService<DataFolder>());
        try
        {
            // under another name first, so the server never reads half of it
            File.WriteAllText(file + ".tmp", JsonSerializer.Serialize(new WaitingBot(platform, token)));
            File.Move(file + ".tmp", file, overwrite: true);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException)
        {
            return Fail($"The token could not be handed over: {e.Message} Run this as an administrator.");
        }
        return WaitForServer(file);
    }

    // the service encrypts with keys only it has, so it does the adding
    private static int WaitForServer(string file)
    {
        for (var looks = 0; looks < MostLooks; looks++)
        {
            if (!File.Exists(file))
            {
                Console.WriteLine($"{Product.Name} has the token. The bot is under Bots, or the activity log says why it is not.");
                return 0;
            }
            Thread.Sleep(LookAgain);
        }

        File.Delete(file);
        return Fail($"{Product.Name} is not running, so the bot was not added.");
    }

    private static int Fail(string why)
    {
        Console.Error.WriteLine(why);
        return 1;
    }

    /// <summary>add the bot that is waiting, if one is</summary>
    public static async Task Take(DataFolder folder, Bots bots, ActivityLog activity, CancellationToken stop)
    {
        if (await ReadWaiting(HandoverFile(folder), stop) is not { } waiting)
        {
            return;
        }

        try
        {
            var bot = await bots.Add(new NewBot(waiting.Platform, waiting.Token), By, stop);
            activity.Record(By, null, "bots", "bots.add", $"Added the bot {bot.Name}", "ok", target: bot.Name);
        }
        catch (BotProblem e)
        {
            activity.Record(By, null, "bots", "bots.add", "A bot could not be added", "failed", e.Message);
        }
    }

    // the token never stays on disk, readable or not
    private static async Task<WaitingBot?> ReadWaiting(string file, CancellationToken stop)
    {
        if (!File.Exists(file))
        {
            return null;
        }

        var text = await File.ReadAllTextAsync(file, stop);
        File.Delete(file);
        try
        {
            return JsonSerializer.Deserialize<WaitingBot>(text);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
