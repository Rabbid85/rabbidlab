using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;

namespace RabbidLab.Server;

/// <summary>settings.json, secrets in it are encrypted. Null always means Rabbid Lab's own default</summary>
public sealed class ConsoleSettings
{
    /// <summary>off means only on Install now</summary>
    public bool AutomaticUpdates { get; set; } = true;

    /// <summary>Dev only, shows the DEV buttons</summary>
    public bool DevTools { get; set; }

    /// <summary>Dev only, the MFA step can be skipped</summary>
    public bool DevSkipMfa { get; set; } = true;

    public string? LabName { get; set; }

    /// <summary>PNG or SVG as a data URL</summary>
    public string? LabIcon { get; set; }

    public string? Accent { get; set; } = "#5900FF";

    /// <summary>what the client and this server are called on people's computers</summary>
    public string? ClientName { get; set; }

    /// <summary>the line under the name, the page fills in tags such as {username}</summary>
    public string? LabTagline { get; set; }

    /// <summary>one of Brand.Backgrounds</summary>
    public string? SignInBackground { get; set; }

    /// <summary>one of Brand.Cards</summary>
    public string? SignInCard { get; set; }

    /// <summary>one of Brand.Sizes</summary>
    public string? SignInSize { get; set; }

    /// <summary>when the quote changes, one of Brand.QuoteModes</summary>
    public string? SignInQuote { get; set; }

    /// <summary>one of Brand.QuoteKinds</summary>
    public string? SignInQuoteKind { get; set; }

    public List<SignInQuote>? SignInQuotes { get; set; }

    /// <summary>for people who picked System in Appearance, just as the page sent it</summary>
    public string? LabLook { get; set; }

    /// <summary>sign out after this long without a click or a key, 0 is never</summary>
    public int IdleMinutes { get; set; } = 30;

    /// <summary>wrong passwords before a name is locked</summary>
    public int LockAfter { get; set; } = 10;

    /// <summary>how long the AD audit keeps what it read</summary>
    public int AuditDays { get; set; } = 90;
}

public sealed class SettingsStore(DataFolder folder, IDataProtectionProvider protection)
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private readonly JsonFile<ConsoleSettings> file = folder.Json<ConsoleSettings>("settings.json", Json);
    private readonly IDataProtector protector = protection.CreateProtector("RabbidLab.Settings.Secrets");

    public ConsoleSettings Current
    {
        get
        {
            var settings = file.Read();
            Brand.Named = settings.LabName;
            return settings;
        }
    }

    public void Change(Action<ConsoleSettings> change)
    {
        lock (file.Gate)
        {
            // on a copy, others may be reading the current ones
            var settings = JsonSerializer.Deserialize<ConsoleSettings>(JsonSerializer.Serialize(file.Read(), Json), Json) ?? new();
            change(settings);
            file.Save(settings);
            Brand.Named = settings.LabName;
        }
    }

    public string Encrypt(string plain) => protector.Protect(plain);

    /// <summary>null when there is none, or the keys it was saved with are gone</summary>
    public string? TryDecrypt(string? encrypted)
    {
        if (string.IsNullOrEmpty(encrypted))
        {
            return null;
        }

        try
        {
            return protector.Unprotect(encrypted);
        }
        catch (CryptographicException)
        {
            return null;
        }
    }
}
