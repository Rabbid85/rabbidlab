using System.Security.Cryptography;
using System.Text;

namespace RabbidLab.Server;

/// <summary>
/// The setup code: setting Rabbid Lab up from another computer takes it, so not just anyone becomes the administrator.
/// It is in setup-code.txt in the data folder, in the server's log, and printed by --setup-code.
/// </summary>
public sealed class SetupCode(DataFolder folder, Accounts accounts, TimeProvider clock)
{
    public const string Header = "X-Rabbid-Lab-Setup";
    public const string FileName = "setup-code.txt";
    private const string Letters = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789"; // no 0/O or 1/I to misread
    private const string Missing = "Enter the setup code.";
    private const string Wrong = "The setup code is incorrect.";
    private readonly Limiter limiter = new(5, clock, byAddress: true);
    private readonly Lock gate = new();
    private readonly string path = Path.Combine(folder.Path, FileName);
    private string? code;

    /// <summary>The code, made the first time it is asked for; null once Rabbid Lab is set up.</summary>
    public string? Current()
    {
        if (accounts.SetUp)
        {
            return null;
        }
        lock (gate)
        {
            if (code is not null)
            {
                return code;
            }
            try
            {
                // The one from before a restart still works, so a code someone noted down isn't lost.
                var kept = File.Exists(path) ? File.ReadAllText(path).Trim() : "";
                if (kept.Length == 14 && Plain(kept).Length == 12 && Plain(kept).All(Letters.Contains))
                {
                    return code = kept;
                }
                var raw = RandomNumberGenerator.GetString(Letters, 12);
                code = $"{raw[..4]}-{raw[4..8]}-{raw[8..]}";
                File.WriteAllText(path, code);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                folder.Log.LogWarning(e, "{File} could not be written; the setup code is in this log only", FileName);
            }
            return code;
        }
    }

    /// <summary>Whether this request has to bring the code: Rabbid Lab isn't set up, and it isn't from the server itself.</summary>
    public bool Needed(HttpContext context) => !accounts.SetUp && !AtServer.Setup(context);

    /// <summary>Why a setup request is refused (the answer to send), or null when it may go on.</summary>
    public IResult? Refuse(HttpContext context)
    {
        if (!Needed(context))
        {
            return null;
        }
        // Never sent over plain HTTP from another computer, on a GET either.
        if (PlainHttp.Exposed(context))
        {
            return Results.Json(new { error = PlainHttp.Refused, plain = true }, statusCode: StatusCodes.Status403Forbidden);
        }
        var typed = Plain(context.Request.Headers[Header].ToString());
        if (typed.Length == 0)
        {
            return Results.Json(new { error = Missing, setupCode = true }, statusCode: StatusCodes.Status403Forbidden);
        }
        var from = ActivityLog.Address(context);
        if (!limiter.Take(from))
        {
            return Results.Json(new { error = "Too many incorrect setup codes. Wait a few minutes, then try again.", setupCode = true }, statusCode: StatusCodes.Status429TooManyRequests);
        }
        if (Current() is not { } right || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(Plain(right)), Encoding.UTF8.GetBytes(typed)))
        {
            return Results.Json(new { error = Wrong, setupCode = true }, statusCode: StatusCodes.Status403Forbidden);
        }
        limiter.GiveBack(from);
        return null;
    }

    /// <summary>Rabbid Lab is set up: the code is gone.</summary>
    public void Done()
    {
        lock (gate)
        {
            code = null;
            try
            {
                File.Delete(path);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Left: it opens nothing once Rabbid Lab is set up.
            }
        }
    }

    /// <summary>Says the code in the server's log as it starts, while Rabbid Lab isn't set up.</summary>
    public void Announce(ILogger log)
    {
        if (Current() is { } now)
        {
            log.LogWarning("{Product} is not set up yet. Setting it up from another computer takes this setup code: {Code}. It is also in {Path}. On the server itself, at its localhost address, no code is needed.",
                Product.Title, now, path);
        }
    }

    /// <summary>--setup-code: prints the setup code, on the machine Rabbid Lab is on. The exit code, or null to run.</summary>
    public static int? Command(WebApplication app, string[] args)
    {
        if (!args.Contains("--setup-code"))
        {
            return null;
        }
        if (app.Services.GetRequiredService<SetupCode>().Current() is not { } now)
        {
            Console.WriteLine($"{Product.Name} is already set up. Sign in instead.");
            return 0;
        }
        Console.WriteLine($"Setup code: {now}");
        Console.WriteLine($"Enter it on the page that sets {Product.Name} up from another computer. It stops working once {Product.Name} is set up.");
        return 0;
    }

    // Dashes, spaces and case don't count, so XXXX-XXXX-XXXX and xxxxxxxxxxxx are the same code.
    private static string Plain(string text) => new([.. text.ToUpperInvariant().Where(char.IsAsciiLetterOrDigit)]);
}
