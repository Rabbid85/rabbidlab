using System.Text.Json.Serialization;

namespace RabbidLab.Server;

/// <summary>directory-tools.json: the account we use in AD, password encrypted</summary>
public sealed class DirectoryToolsFile
{
    public string? Domain { get; set; }

    public string? Account { get; set; }

    public string? Password { get; set; }

    /// <summary>the whole domain or one OU, nothing outside it gets changed</summary>
    public string? Scope { get; set; }

    public string? NewUsers { get; set; }

    /// <summary>same place as new users when empty</summary>
    public string? NewGroups { get; set; }

    public string? NewComputers { get; set; }

    /// <summary>every new user goes into these</summary>
    public List<string>? NewUserGroups { get; set; }

    /// <summary>where offboarded accounts go, unless the job says otherwise</summary>
    public string? LeaverOu { get; set; }

    /// <summary>and their home folders</summary>
    public string? ArchiveShare { get; set; }

    /// <summary>we made the account ourselves, nobody gave it to us</summary>
    public bool Made { get; set; }

    public string? By { get; set; }

    public DateTime? At { get; set; }

    /// <summary>delegated or admin, older setups have nothing here</summary>
    public string? Kind { get; set; }

    /// <summary>a domain admin we made, so its password changes every 30 days</summary>
    public bool Rotates { get; set; }

    /// <summary>empty when someone else looks after the password</summary>
    public DateTime? PasswordSet { get; set; }

    /// <summary>reading as this computer, never saved</summary>
    [JsonIgnore]
    public bool ReadOnly { get; set; }

    /// <summary>others hold on to the loaded one, so change a copy</summary>
    public DirectoryToolsFile With(Action<DirectoryToolsFile> change)
    {
        var copy = (DirectoryToolsFile) MemberwiseClone();
        change(copy);
        return copy;
    }
}

/// <summary>directory-read-only.json: whether we may read AD as this computer before an account is set up</summary>
public sealed class DirectoryReadOnlyFile
{
    public bool On { get; set; }

    public string? By { get; set; }

    public DateTime? At { get; set; }
}
