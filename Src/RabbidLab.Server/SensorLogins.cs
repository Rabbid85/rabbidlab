namespace RabbidLab.Server;

/// <summary>saved credentials for sensors, secrets encrypted</summary>
public sealed class SavedLogin
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";

    /// <summary>user, key, community or snmpv3. Null in old files</summary>
    public string? Kind { get; set; }
    public string? Username { get; set; }

    /// <summary>password, API key or community, whatever the kind has</summary>
    public string Password { get; set; } = "";
    public string? Auth { get; set; }
    public string? Privacy { get; set; }
    public string? PrivacyPassword { get; set; }
    public DateTime Added { get; set; }
    public string? AddedBy { get; set; }

    public string KindNow => Kind ?? (Username is null ? "key" : "user");
}

public sealed class SavedLoginsFile
{
    public List<SavedLogin> Logins { get; set; } = [];
}

/// <summary>credentials as typed on the page</summary>
public sealed record LoginForm(
    string? Name,
    string? Username,
    string? Password,
    string? Kind = null,
    string? Auth = null,
    string? Privacy = null,
    string? PrivacyPassword = null);

/// <summary>ready to use, secrets in plain text, so don't hand it to the page</summary>
public sealed record Login(
    string? Username,
    string Password,
    string Kind = "user",
    string? Auth = null,
    string? Privacy = null,
    string? PrivacyPassword = null)
{
    public static Login From(LoginForm form, string kind) => new(
        form.Username?.Trim(),
        form.Password!,
        kind,
        form.Auth == "SHA-1" ? "SHA-1" : "SHA-256",
        form.Privacy == "None" ? "None" : "AES-128",
        form.PrivacyPassword);
}

/// <summary>one set of credentials can do many sensors, and goes with the last one</summary>
public sealed class SensorLogins(DataFolder folder, SettingsStore secrets, TimeProvider clock)
{
    private readonly JsonFile<SavedLoginsFile> file = folder.Json<SavedLoginsFile>("sensor-logins.json", JsonStyle.Indented);

    /// <summary>for the page, no secrets</summary>
    public IReadOnlyList<object> List(IEnumerable<Sensor> sensors)
    {
        var uses = sensors.CountBy(sensor => sensor.Login ?? "").ToDictionary();
        lock (file.Gate)
        {
            return
            [
                .. file.Read().Logins.OrderBy(login => login.Name, StringComparer.OrdinalIgnoreCase).Select(login => new
                {
                    login.Id,
                    login.Name,
                    kind = login.KindNow,
                    login.Username,
                    used = uses.GetValueOrDefault(login.Id),
                }),
            ];
        }
    }

    public string? KindOf(string? id) => Find(id)?.KindNow;

    /// <summary>null when it's gone, or was encrypted on another install</summary>
    public Login? Get(string? id)
    {
        if (Find(id) is not { } saved || secrets.TryDecrypt(saved.Password) is not { } password)
        {
            return null;
        }
        return new Login(
            saved.Username,
            password,
            saved.KindNow,
            saved.Auth,
            saved.Privacy,
            secrets.TryDecrypt(saved.PrivacyPassword));
    }

    /// <summary>why these can't be used, or null</summary>
    public static string? Problem(LoginForm form, string kind)
    {
        var needsUser = kind is "user" or "snmpv3";
        if (string.IsNullOrEmpty(form.Password) || (needsUser && string.IsNullOrWhiteSpace(form.Username)))
        {
            return kind switch
            {
                "key" => "Paste the API key, or select a saved one.",
                "community" => "Enter the community string, or select a saved one.",
                "snmpv3" => "Enter the SNMPv3 username and authentication password, or select a saved user.",
                _ => "Enter the username and password, or select saved credentials.",
            };
        }

        var isTooLong = form.Username?.Length > 120
            || form.Password.Length > 500
            || form.PrivacyPassword?.Length > 500
            || form.Name?.Length > 60;
        if (isTooLong)
        {
            return "Too long. Usernames can be up to 120 characters and names up to 60.";
        }

        // the protocol itself wants 8
        var isPrivacyShort = form.Privacy != "None" && (form.PrivacyPassword ?? "").Length < 8;
        return kind == "snmpv3" && (form.Password.Length < 8 || isPrivacyShort)
            ? "SNMPv3 authentication and privacy passwords must be at least 8 characters."
            : null;
    }

    /// <summary>gives back its id</summary>
    public string Add(LoginForm form, string kind, string by)
    {
        var typed = Login.From(form, kind);
        var saved = new SavedLogin
        {
            Id = Ids.New(),
            Kind = kind,
            Name = NameFor(form, kind),
            Password = secrets.Encrypt(typed.Password),
            Added = clock.GetUtcNow().UtcDateTime,
            AddedBy = by,
        };
        if (kind is "user" or "snmpv3")
        {
            saved.Username = typed.Username;
        }
        if (kind == "snmpv3")
        {
            saved.Auth = typed.Auth;
            saved.Privacy = typed.Privacy;
            saved.PrivacyPassword = typed.Privacy == "None" ? null : secrets.Encrypt(typed.PrivacyPassword!);
        }

        lock (file.Gate)
        {
            var logins = file.Read();
            logins.Logins.Add(saved);
            file.Save(logins);
        }
        return saved.Id;
    }

    /// <summary>drops the ones no sensor uses</summary>
    public void Prune(IEnumerable<Sensor> sensors)
    {
        var used = sensors.Select(sensor => sensor.Login).ToHashSet();
        lock (file.Gate)
        {
            var logins = file.Read();
            if (logins.Logins.RemoveAll(login => !used.Contains(login.Id)) > 0)
            {
                file.Save(logins);
            }
        }
    }

    private static string NameFor(LoginForm form, string kind)
    {
        if (!string.IsNullOrWhiteSpace(form.Name))
        {
            return form.Name.Trim();
        }
        if (!string.IsNullOrWhiteSpace(form.Username))
        {
            return form.Username.Trim();
        }
        return kind == "community" ? "SNMP community" : "API key";
    }

    private SavedLogin? Find(string? id)
    {
        lock (file.Gate)
        {
            return file.Read().Logins.Find(login => login.Id == id);
        }
    }
}
