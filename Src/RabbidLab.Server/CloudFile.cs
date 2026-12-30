namespace RabbidLab.Server;

/// <summary>what cloud.json holds, the certificate in it is encrypted</summary>
public sealed class CloudFile
{
    public string? Tenant { get; set; }
    public string? TenantName { get; set; }
    public string? Domain { get; set; }

    /// <summary>the onmicrosoft.com domain, Exchange wants that one</summary>
    public string? Initial { get; set; }

    /// <summary>an app made by hand has only this id, not the two below</summary>
    public string? AppId { get; set; }
    public string? AppObjectId { get; set; }
    public string? ServicePrincipalId { get; set; }

    public string? Certificate { get; set; }
    public string? Thumbprint { get; set; }
    public DateTime? Connected { get; set; }
    public string? ConnectedBy { get; set; }
    public bool Exchange { get; set; }
    public List<string> Subscriptions { get; set; } = [];

    /// <summary>what connecting couldn't do, in words</summary>
    public List<string> Notes { get; set; } = [];

    /// <summary>empty in a file that never wrote them down, that app has FirstPermissions</summary>
    public List<string> Permissions { get; set; } = [];

    /// <summary>the directory role it reads Exchange with</summary>
    public string? Role { get; set; }

    /// <summary>somebody ran the script themselves</summary>
    public bool Manual { get; set; }

    /// <summary>the script's certificate, waiting for its app to be connected</summary>
    public string? Pending { get; set; }
}
