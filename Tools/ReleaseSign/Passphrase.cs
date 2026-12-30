using System.Text;

namespace RabbidLab.ReleaseSign;

/// <summary>the passphrase of a backup, from RABBIDLAB_RELEASE_PASSPHRASE or typed</summary>
internal static class Passphrase
{
    public const int Shortest = 16;

    private static string? Given
    {
        get
        {
            var given = Environment.GetEnvironmentVariable("RABBIDLAB_RELEASE_PASSPHRASE");
            return string.IsNullOrEmpty(given) ? null : given;
        }
    }

    public static string OfBackup() => Given ?? Ask("Passphrase: ");

    /// <summary>typed twice, a typo in it makes the backup useless</summary>
    public static string ForNewBackup()
    {
        if (Given is { } given)
        {
            return given;
        }

        var typed = Ask("Passphrase: ");
        if (Ask("Type the passphrase again: ") != typed)
        {
            throw new InvalidOperationException("The passphrases do not match. Nothing was written.");
        }

        return typed;
    }

    private static string Ask(string prompt)
    {
        Console.Error.Write(prompt);
        return Console.IsInputRedirected ? Console.ReadLine() ?? "" : ReadHidden();
    }

    private static string ReadHidden()
    {
        var typed = new StringBuilder();
        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter)
            {
                Console.Error.WriteLine();
                return typed.ToString();
            }

            if (key.Key == ConsoleKey.Backspace)
            {
                typed.Length = Math.Max(0, typed.Length - 1);
            }
            else if (!char.IsControl(key.KeyChar))
            {
                typed.Append(key.KeyChar);
            }
        }
    }
}
