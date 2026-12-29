using System.Net.Mail;
using System.Text.RegularExpressions;

namespace RabbidLab.Server;

public sealed partial class Mail
{
    private const int MostRecipients = 20;
    private const string BadFrom = "From must be an email address, for example rabbidlab@example.com.";

    /// <summary>everything's filled in that it needs to send</summary>
    public static bool Ready(MailSettings settings)
    {
        if (settings.To.Count == 0 || string.IsNullOrEmpty(settings.From))
        {
            return false;
        }
        if (settings.Provider != "m365")
        {
            return !string.IsNullOrEmpty(settings.Host);
        }
        return new[] { settings.Tenant, settings.ClientId, settings.ClientSecret }.All(value => !string.IsNullOrEmpty(value));
    }

    /// <summary>for the page, never with the secrets</summary>
    public static object View(MailSettings settings) => new
    {
        settings.Provider,
        settings.Host,
        settings.Port,
        settings.Security,
        settings.Username,
        settings.From,
        settings.To,
        settings.Tenant,
        settings.ClientId,
        hasPassword = !string.IsNullOrEmpty(settings.Password),
        hasSecret = !string.IsNullOrEmpty(settings.ClientSecret),
    };

    public static (MailSettings? Settings, string? Problem) Read(MailForm form, MailSettings? old, SettingsStore secrets)
    {
        var provider = form.Provider is "gmail" or "m365" ? form.Provider : "smtp";
        var to = (form.To ?? [])
            .Select(address => address.Trim())
            .Where(address => address.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase);
        var settings = new MailSettings { Provider = provider, To = [.. to] };

        var same = old?.Provider == provider ? old : null;
        var problem = WhyNotTo(settings.To) ?? provider switch
        {
            "gmail" => ReadGmail(settings, form, same, secrets),
            "m365" => ReadMicrosoft(settings, form, same, secrets),
            _ => ReadSmtp(settings, form, same, secrets),
        };
        return problem is null ? (settings, null) : (null, problem);
    }

    private static string? WhyNotTo(List<string> to)
    {
        if (to.Count == 0)
        {
            return "Add at least one recipient under Send alerts to.";
        }
        if (to.Count > MostRecipients)
        {
            return $"Enter {MostRecipients} addresses or fewer. For more recipients, use a distribution list.";
        }
        return to.Find(address => !IsAddress(address)) is { } wrong ? $"{wrong} is not a valid email address." : null;
    }

    private static string? ReadGmail(MailSettings settings, MailForm form, MailSettings? old, SettingsStore secrets)
    {
        var address = form.Username?.Trim();
        if (!IsAddress(address))
        {
            return "Enter the Gmail address to send alerts from.";
        }

        settings.Host = "smtp.gmail.com";
        settings.Username = address;
        settings.From = address;

        // google shows app passwords with spaces in them
        settings.Password = string.IsNullOrEmpty(form.Password) ? old?.Password : secrets.Encrypt(form.Password.Replace(" ", ""));
        return string.IsNullOrEmpty(settings.Password)
            ? "Gmail requires an app password. Create one in your Google Account under Security > 2-Step Verification > App passwords."
            : null;
    }

    private static string? ReadMicrosoft(MailSettings settings, MailForm form, MailSettings? old, SettingsStore secrets)
    {
        if (!ReadFrom(settings, form))
        {
            return BadFrom;
        }

        settings.Tenant = form.Tenant?.Trim();
        settings.ClientId = form.ClientId?.Trim();
        if (!TenantName().IsMatch(settings.Tenant ?? "") || !Guid.TryParse(settings.ClientId, out _))
        {
            return "Microsoft 365 requires the tenant (ID or domain, such as contoso.onmicrosoft.com) and the application (client) ID of the app registration.";
        }

        settings.ClientSecret = string.IsNullOrEmpty(form.ClientSecret) ? old?.ClientSecret : secrets.Encrypt(form.ClientSecret);
        return string.IsNullOrEmpty(settings.ClientSecret) ? "Microsoft 365 requires the client secret of the app registration." : null;
    }

    private static string? ReadSmtp(MailSettings settings, MailForm form, MailSettings? old, SettingsStore secrets)
    {
        if (!ReadFrom(settings, form))
        {
            return BadFrom;
        }

        settings.Host = form.Host?.Trim();
        settings.Port = form.Port ?? 587;
        settings.Security = form.Security is "ssl" or "none" ? form.Security : "starttls";
        settings.Username = string.IsNullOrWhiteSpace(form.Username) ? null : form.Username.Trim();
        if (settings.Host is not { Length: > 0 and <= 200 } || settings.Port is < 1 or > 65535)
        {
            return "Enter the SMTP server name, for example smtp.example.com, and the port.";
        }

        if (!string.IsNullOrEmpty(form.Password))
        {
            settings.Password = secrets.Encrypt(form.Password);
            return null;
        }
        if (settings.Username is null || string.IsNullOrEmpty(old?.Password))
        {
            return null;
        }

        // or anyone who can edit this gets the password sent to a server of their own
        if (!settings.Host.Equals(old.Host, StringComparison.OrdinalIgnoreCase))
        {
            return $"Enter the password again. The saved one is for {old.Host}.";
        }
        settings.Password = old.Password;
        return null;
    }

    private static bool ReadFrom(MailSettings settings, MailForm form)
    {
        settings.From = form.From?.Trim();
        return IsAddress(settings.From);
    }

    private static bool IsAddress(string? text) => MailAddress.TryCreate(text, out _);

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9.-]{0,99}$")]
    private static partial Regex TenantName();
}
