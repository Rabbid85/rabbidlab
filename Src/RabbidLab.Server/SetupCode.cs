namespace RabbidLab.Server;

/// <summary>setting us up from another computer takes this code, or whoever finds the page first is the administrator</summary>
public sealed class SetupCode(DataFolder folder, Accounts accounts, TimeProvider clock)
{
    public const string Header = "X-Rabbid-Lab-Setup";
    public const string FileName = "setup-code.txt";

    private readonly Limiter limiter = new(5, clock, byAddress: true);
    private readonly Lock gate = new();
    private readonly string path = Path.Combine(folder.Path, FileName);
    private string? code;

    /// <summary>--setup-code prints it. Null means start normally</summary>
    public static int? Command(WebApplication app, string[] args)
    {
        if (!args.Contains("--setup-code"))
        {
            return null;
        }

        if (app.Services.GetRequiredService<SetupCode>().Current() is not { } code)
        {
            Console.WriteLine($"{Product.Name} is already set up. Sign in instead.");
            return 0;
        }

        Console.WriteLine($"Setup code: {code}");
        Console.WriteLine(
            $"Enter it on the page that sets {Product.Name} up from another computer. It stops working once {Product.Name} is set up.");
        return 0;
    }

    /// <summary>made the first time somebody asks, null once we're set up</summary>
    public string? Current()
    {
        if (accounts.SetUp)
        {
            return null;
        }

        lock (gate)
        {
            code ??= ReadOrMake();
            return code;
        }
    }

    public bool Needed(HttpContext context) => !accounts.SetUp && !AtServer.Setup(context);

    /// <summary>null when the request may go on</summary>
    public IResult? Refuse(HttpContext context)
    {
        if (!Needed(context))
        {
            return null;
        }

        // the gate only looks at what's posted, this one is on every request
        if (PlainHttp.Exposed(context))
        {
            return PlainHttp.Refuse();
        }

        var typed = LettersIn(context.Request.Headers[Header].ToString());
        if (typed.Length == 0)
        {
            return Ask("Enter the setup code.", StatusCodes.Status403Forbidden);
        }

        var from = ActivityLog.Address(context);
        if (!limiter.Take(from))
        {
            return Ask("Too many incorrect setup codes. Wait a few minutes, then try again.", StatusCodes.Status429TooManyRequests);
        }

        if (Current() is not { } right || !SecretText.Same(LettersIn(right), typed))
        {
            return Ask("The setup code is incorrect.", StatusCodes.Status403Forbidden);
        }

        limiter.GiveBack(from);
        return null;
    }

    /// <summary>we're set up, so the code is gone</summary>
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
                // it opens nothing anymore anyway
            }
        }
    }

    /// <summary>puts it in the server's log at the start</summary>
    public void Announce(ILogger log)
    {
        if (Current() is not { } now)
        {
            return;
        }

        const string text =
            "{Product} is not set up yet. Setting it up from another computer takes this setup code: {Code}. It is also in {Path}. "
            + "On the server itself, at its localhost address, no code is needed.";
        log.LogWarning(text, Product.Title, now, path);
    }

    private static IResult Ask(string error, int status) => Results.Json(new { error, setupCode = true }, statusCode: status);

    // dashes, spaces and case don't matter
    private static string LettersIn(string text) => string.Concat(text.ToUpperInvariant().Where(char.IsAsciiLetterOrDigit));

    // the one from before a restart is still good, somebody may have written it down
    private string ReadOrMake()
    {
        var made = TypedCode.New();
        try
        {
            var kept = File.Exists(path) ? File.ReadAllText(path).Trim() : "";
            if (IsCode(kept))
            {
                return kept;
            }

            File.WriteAllText(path, made);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            folder.Log.LogWarning(e, "{File} could not be written; the setup code is in this log only", FileName);
        }

        return made;
    }

    private static bool IsCode(string text)
    {
        var letters = LettersIn(text);
        return text.Length == TypedCode.Length + 2 && letters.Length == TypedCode.Length && letters.All(TypedCode.Letters.Contains);
    }
}
