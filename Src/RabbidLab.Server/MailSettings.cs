namespace RabbidLab.Server;

public sealed class MailSettings
{
    /// <summary>gmail, smtp or m365</summary>
    public string Provider { get; set; } = "smtp";
    public string? Host { get; set; }
    public int Port { get; set; } = 587;

    /// <summary>starttls, ssl or none</summary>
    public string Security { get; set; } = "starttls";
    public string? Username { get; set; }

    /// <summary>encrypted, the client secret too</summary>
    public string? Password { get; set; }
    public string? From { get; set; }
    public List<string> To { get; set; } = [];
    public string? Tenant { get; set; }
    public string? ClientId { get; set; }
    public string? ClientSecret { get; set; }

    /// <summary>same server, one recipient</summary>
    public MailSettings For(string address)
    {
        var copy = (MailSettings) MemberwiseClone();
        copy.To = [address];
        return copy;
    }
}

/// <summary>an empty password or secret keeps the saved one</summary>
public sealed record MailForm(
    string? Provider = null,
    string? Host = null,
    int? Port = null,
    string? Security = null,
    string? Username = null,
    string? Password = null,
    string? From = null,
    List<string>? To = null,
    string? Tenant = null,
    string? ClientId = null,
    string? ClientSecret = null);
