using System.Security.Cryptography;

namespace RabbidLab.Server;

/// <summary>the ways back in when nobody can sign in, run on the server as an administrator. Null means start normally</summary>
public static class SignInCommands
{
    /// <summary>--add-admin [username], the new password is printed once</summary>
    public static int? AddAdminCommand(this WebApplication app, string[] args)
    {
        if (!args.Contains("--add-admin"))
        {
            return null;
        }

        var username = ValueAfter(args, "--add-admin") ?? "admin";
        var password = Convert.ToBase64String(RandomNumberGenerator.GetBytes(15)).Replace('+', 'x').Replace('/', 'y');
        if (Accounts.Problem(username, password) is { } problem)
        {
            Console.Error.WriteLine(problem);
            return 1;
        }

        app.Services.GetRequiredService<Accounts>().AddAdmin(username, password);
        app.Services.GetRequiredService<Roles>().Grant(Roles.Admin, new Member { Kind = Member.Local, Name = username });
        Record(app, username, "sign-in", "account.add-admin", "Added an administrator from the command line");
        Console.WriteLine($"{username} can sign in to {Product.Name} with the password {password}");
        return 0;
    }

    /// <summary>--unlock username, for a name with too many wrong passwords</summary>
    public static int? UnlockCommand(this WebApplication app, string[] args)
    {
        if (!args.Contains("--unlock"))
        {
            return null;
        }

        if (ValueAfter(args, "--unlock") is not { } username)
        {
            Console.Error.WriteLine("Specify a username: --unlock <username>");
            return 1;
        }

        // local or the domain's, whichever is locked. The server that's running picks it up from the file
        string[] keys = [SignInLocks.Key(SignIn.Local, username), SignInLocks.Key(SignIn.Directory, username)];
        if (SignInLocks.UnlockInFile(app.Services.GetRequiredService<DataFolder>(), keys) == 0)
        {
            Console.WriteLine($"{username} is not locked out.");
            return 0;
        }

        Record(app, username, "sign-in", "signin.unlock", "Unlocked from the command line");
        Console.WriteLine($"{username} can sign in to {Product.Name} again.");
        return 0;
    }

    /// <summary>--reset-mfa username, prints the one-time code for setting up a new app</summary>
    public static int? ResetMfaCommand(this WebApplication app, string[] args)
    {
        if (!args.Contains("--reset-mfa"))
        {
            return null;
        }

        if (ValueAfter(args, "--reset-mfa") is not { } username)
        {
            Console.Error.WriteLine("Specify a username: --reset-mfa <username>");
            return 1;
        }

        var mfa = app.Services.GetRequiredService<Mfa>();
        var accounts = mfa.WithName(username);
        if (accounts.Count == 0)
        {
            Console.Error.WriteLine($"MFA is not set up for {username}.");
            return 1;
        }

        foreach (var (source, name) in accounts)
        {
            var code = mfa.Reset(source, name);
            Record(app, name, "access", "mfa.reset", "Reset MFA from the command line");
            Console.WriteLine(
                $"{name} ({source}): at the next sign-in to {Product.Name}, enter the password, then this one-time code, "
                + $"then set up the new authenticator app: {code}");
        }

        Console.WriteLine($"Each code can be used once and expires after {(int) Mfa.ResetLife.TotalHours} hours.");
        return 0;
    }

    private static string? ValueAfter(string[] args, string command)
    {
        var value = args.ElementAtOrDefault(Array.IndexOf(args, command) + 1);
        return value is null || value.StartsWith('-') ? null : value;
    }

    private static void Record(WebApplication app, string username, string area, string action, string title) =>
        app.Services.GetRequiredService<ActivityLog>().Record(username, null, area, action, title, "ok");
}
