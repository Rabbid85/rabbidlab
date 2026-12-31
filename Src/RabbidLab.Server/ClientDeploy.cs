using System.Globalization;
using System.Text;

namespace RabbidLab.Server;

/// <summary>client-deploy.json</summary>
public sealed class ClientDeployFile
{
    public string? Gpo { get; set; }
    public string? Server { get; set; }
    public string? Version { get; set; }
    public string? By { get; set; }
    public DateTime? At { get; set; }

    /// <summary>by computer name in capitals</summary>
    public Dictionary<string, InstallLogRead>? Logs { get; set; }
}

public sealed record ClientDeployView(
    bool Gpmc,
    string? Domain,
    string? Gpo,
    string? Name,
    bool Linked,
    string? Server,
    string? Version,
    string? By,
    DateTime? At,
    string[] ClientPaths,
    string ThisVersion);

/// <summary>the login is for when the service account can't touch Group Policy, never saved</summary>
public sealed record ClientDeployForm(string? Server, string? Username = null, string? Password = null)
{
    public GpoLogin Login => new(Username, Password);
}

/// <summary>the installer, and what it gets told: the server's address and its key</summary>
public sealed record ClientInstaller(byte[] Msi, string? Server, string? Fingerprint);

public sealed partial class DirectoryTools
{
    public const string ClientGpoName = "Rabbid Lab Client";
    public const string ClientExe = @"C:\Program Files\Rabbid Lab Client\RabbidLab-Client.exe";
    public const string GuardExe = @"C:\Program Files\Rabbid Lab Client\RabbidLab-Client-Guard.exe";

    // Preferences for Scheduled Tasks and Registry, each with the GUID of the editor for it
    private static readonly (string Extension, string Editor)[] DeployExtensions =
    [
        ("{AADCED64-746C-4633-A97C-D61349046527}", "{CAB54552-DEEA-4691-817E-ED4A4D1AFC72}"),
        ("{B087BE9D-ED37-454F-AF9C-04291E351182}", "{BEE07A6A-EC9F-4659-B8C9-0B1937907C83}"),
    ];

    private readonly JsonFile<ClientDeployFile> deploy = folder.Json<ClientDeployFile>("client-deploy.json", JsonStyle.Indented);

    private sealed record GpoFiles(string Gpo, string Folder, (string User, string Password) Account);

    public async Task<ClientDeployView> ClientDeploy(CancellationToken stop)
    {
        var settings = GetSetup();
        var deployed = Deployed();
        string? name = null;
        var isLinked = false;

        if (deployed.Gpo is not null)
        {
            using var ldap = await Open(stop);
            name = (await FindPolicy(ldap, deployed.Gpo, stop))?.Text("displayName");
            isLinked = name is not null && await DomainLink(ldap, deployed.Gpo, stop) is { } link && !IsOff(link);
        }

        return new ClientDeployView(
            Gpmc.Here,
            settings.Domain,
            name is null ? null : deployed.Gpo,
            name,
            isLinked,
            deployed.Server,
            deployed.Version,
            deployed.By,
            deployed.At,
            [ClientExe, GuardExe],
            Product.ClientVersion);
    }

    /// <summary>makes the GPO or updates ours, then links it. Computers pick it up on their next policy refresh</summary>
    public async Task<string> DeployClient(ClientInstaller installer, GpoLogin login, string by, CancellationToken stop)
    {
        var server = ServerAddress(installer.Server);
        var settings = GetSetup();
        var account = SysvolLogin(settings, login);

        var gpo = await ClientGpo(login, stop);
        var files = new GpoFiles(gpo, $@"\\{settings.Domain}\SYSVOL\{settings.Domain}\Policies\{gpo}", account);
        await WriteClientGpo(files, installer with { Server = server }, stop);
        await Change(login, (ldap, _) => BumpClientGpo(ldap, files, stop), stop);
        await LinkClientGpo(gpo, login, stop);

        lock (deploy.Gate)
        {
            // the old logs go too, every computer tries again after this
            deploy.Save(new ClientDeployFile
            {
                Gpo = gpo,
                Server = server,
                Version = Product.ClientVersion,
                By = by,
                At = DateTime.UtcNow,
            });
        }

        return gpo;
    }

    /// <summary>takes the link off the domain, whoever has the client keeps it</summary>
    public async Task StopClientDeploy(GpoLogin login, CancellationToken stop)
    {
        var gpo = Deployed().Gpo ?? throw new ToolProblem("The client is not deployed by Group Policy.");

        using var ldap = await Open(stop);
        if (await DomainLink(ldap, gpo, stop) is not null)
        {
            await Link(gpo, ldap.BaseDn, new GpoLinkChange(Remove: true), login, stop);
        }
    }

    private static string ServerAddress(string? typed)
    {
        if (!Uri.TryCreate(typed?.Trim(), UriKind.Absolute, out var address) || address.Scheme is not ("https" or "http"))
        {
            throw new ToolProblem("Select the address that computers use to connect to this server.");
        }

        if (address.Scheme != "https")
        {
            throw new ToolProblem("The client connects only over https://. Select this server's https:// address.");
        }

        return address.GetLeftPart(UriPartial.Authority);
    }

    private static async Task<LdapRow?> FindPolicy(ILdap ldap, string gpo, CancellationToken stop)
    {
        string[] attributes = ["displayName", "versionNumber", "gPCMachineExtensionNames"];
        var rows = await ldap.Find($"CN={gpo},{Policies(ldap.BaseDn)}", "(objectClass=groupPolicyContainer)", false, attributes, 1, stop);
        return rows.FirstOrDefault();
    }

    private static async Task<GpoLinks.Entry?> DomainLink(ILdap ldap, string gpo, CancellationToken stop)
    {
        var rows = await ldap.Find(ldap.BaseDn, "(objectClass=*)", false, ["gPLink"], 1, stop);
        return GpoLinks.Parse(rows.FirstOrDefault()?.Text("gPLink"))
            .FirstOrDefault(link => string.Equals(link.Gpo, gpo, StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsOff(GpoLinks.Entry link) => (link.Flags & GpoLinks.Disabled) != 0;

    private ClientDeployFile Deployed()
    {
        lock (deploy.Gate)
        {
            return deploy.Read();
        }
    }

    private async Task<string> ClientGpo(GpoLogin login, CancellationToken stop)
    {
        using (var ldap = await Open(stop))
        {
            if (Deployed().Gpo is { } gpo && await FindPolicy(ldap, gpo, stop) is not null)
            {
                return gpo;
            }

            await RefuseTakenGpoName(ldap, ClientGpoName, null, stop);
        }

        return await RunGpmc(login, target => Gpmc.Create(target, ClientGpoName), stop);
    }

    private async Task WriteClientGpo(GpoFiles files, ClientInstaller installer, CancellationToken stop)
    {
        var now = DateTime.Now;
        var msiPath = $@"{files.Folder}\Machine\Rabbid Lab\RabbidLab-Client.msi";
        Task Write(string path, byte[] bytes) => Sysvol.Write(path, bytes, files.Account.User, files.Account.Password, stop);

        await Write(msiPath, installer.Msi);
        await Write($@"{files.Folder}\Machine\Preferences\ScheduledTasks\ScheduledTasks.xml", GpoXml.InstallTask(msiPath, installer, now));
        await Write($@"{files.Folder}\Machine\Preferences\Registry\Registry.xml", GpoXml.AsrExclusions([ClientExe, GuardExe], now));
    }

    // computers only reread a GPO when its version goes up, in GPT.INI and in AD
    private async Task BumpClientGpo(ILdap ldap, GpoFiles files, CancellationToken stop)
    {
        var policy = await FindPolicy(ldap, files.Gpo, stop)
            ?? throw new ToolProblem("The GPO was not found in Active Directory. Wait a minute for replication and try again.");

        var path = $@"{files.Folder}\GPT.INI";
        var (user, password) = files.Account;
        byte[] ini;
        try
        {
            ini = await Sysvol.Read(path, user, password, stop);
        }
        catch (ToolProblem)
        {
            // brand new GPO, not there yet
            ini = Encoding.ASCII.GetBytes("[General]\r\nVersion=0\r\n");
        }

        var (text, encoding) = GpoText.Decode(ini);
        var (bumped, version) = GpoText.BumpGpt(text, (int) (policy.Number("versionNumber") ?? 0));
        await Sysvol.Write(path, GpoText.Encode(bumped, encoding), user, password, stop);

        var extensions = GpoExtensions.Add(policy.Text("gPCMachineExtensionNames"), DeployExtensions);
        await ldap.Modify(
            policy.Dn,
            [
                new(LdapChange.Replace, "gPCMachineExtensionNames", extensions),
                new(LdapChange.Replace, "versionNumber", version.ToString(CultureInfo.InvariantCulture)),
            ],
            stop);
    }

    private async Task LinkClientGpo(string gpo, GpoLogin login, CancellationToken stop)
    {
        using var ldap = await Open(stop);
        var link = await DomainLink(ldap, gpo, stop);
        if (link is null)
        {
            await Link(gpo, ldap.BaseDn, new GpoLinkChange(Add: true), login, stop);
        }
        else if (IsOff(link))
        {
            await Link(gpo, ldap.BaseDn, new GpoLinkChange(Enabled: true), login, stop);
        }
    }

    // the login they typed, or the service account
    private (string User, string Password) SysvolLogin(DirectoryToolsFile settings, GpoLogin login)
    {
        if (login.Given)
        {
            return (login.Username!.Trim(), login.Password ?? "");
        }

        if (settings.ReadOnly)
        {
            throw new GpoNeedsLogin(ReadOnlyNeedsAdmin);
        }

        var password = secrets.TryDecrypt(settings.Password)
            ?? throw new ToolProblem(
                "The service account password cannot be decrypted on this server. Set up the service account again.",
                StatusCodes.Status409Conflict);
        return ($"{settings.Account}@{settings.Domain}", password);
    }
}
