namespace RabbidLab.Server;

/// <summary>State is installed, pending (nobody approved it yet), failed or none</summary>
public sealed record DeployComputer(
    string Name,
    string? Os,
    bool Controller,
    DateTime? LastSignIn,
    string State,
    string? Version,
    DateTime? Seen,
    bool Online,
    InstallLogRead? Log,
    string? Advice);

/// <summary>Text is the log as read, only its last lines get saved</summary>
public sealed record InstallLogAnswer(DeployComputer Computer, string? Text);

/// <summary>the login is for when the service account isn't an admin over there, never saved</summary>
public sealed record InstallLogForm(string? Computer, string? Username = null, string? Password = null)
{
    public GpoLogin Login => new(Username, Password);
}

/// <summary>the clients that check in, to match up with what's in AD</summary>
public sealed record KnownClients(IReadOnlyList<Client> All, Func<Client, bool> IsOnline);

public sealed partial class DirectoryTools
{
    private const int MostLogs = 300;

    private const string NeedsLocalAdmin =
        "Enter the login of an account that is an administrator on this computer, such as a domain admin. "
        + "It is used once to read the log and is not saved.";

    private static readonly string[] DeployAttributes =
        ["cn", "dNSHostName", "operatingSystem", "lastLogonTimestamp", "userAccountControl"];

    /// <summary>swapped out in the tests</summary>
    public IRemoteFiles Remote { get; set; } = new WindowsRemoteFiles();

    /// <summary>every computer the deploy GPO lands on, straight from AD, none of them get asked</summary>
    public async Task<List<DeployComputer>> DeployComputers(KnownClients clients, CancellationToken stop)
    {
        List<LdapRow> rows;
        using (var ldap = await Open(stop))
        {
            rows = await ldap.Find(ldap.BaseDn, "(objectCategory=computer)", true, DeployAttributes, Ldap.WholeDomain, stop);
        }

        var logs = Deployed().Logs;
        var newest = clients.All
            .GroupBy(client => client.Computer, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(same => same.Key, same => same.MaxBy(client => client.LastSeen), StringComparer.OrdinalIgnoreCase);

        return [.. rows
            .Where(row => !IsDisabled(row))
            .Select(row =>
            {
                var name = CommonName(row);
                var client = newest.GetValueOrDefault(name);
                var isOnline = client is not null && clients.IsOnline(client);
                return DeployComputerFrom(row, client, isOnline, logs?.GetValueOrDefault(LogKey(name)));
            })
            .OrderBy(computer => computer.Name, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>only ever connects to a computer AD knows, by the name AD has for it</summary>
    public async Task<InstallLogAnswer> ReadInstallLog(InstallLogForm form, string by, KnownClients clients, CancellationToken stop)
    {
        var row = await FindDeployComputer(form.Computer, stop);
        var name = CommonName(row);
        if (IsDisabled(row))
        {
            throw new ToolProblem($"The computer {name} is disabled in Active Directory.");
        }

        var host = row.Text("dNSHostName") is { Length: > 0 } dnsName ? dnsName : name;
        var file = await ReadLogFile(name, host, form.Login, stop);
        var log = InstallLog.Parse(file, DateTime.UtcNow, by);
        KeepLog(name, log);

        var client = clients.All
            .Where(client => string.Equals(client.Computer, name, StringComparison.OrdinalIgnoreCase))
            .MaxBy(client => client.LastSeen);
        var computer = DeployComputerFrom(row, client, client is not null && clients.IsOnline(client), log);
        return new InstallLogAnswer(computer, file is null ? null : InstallLog.Decode(file.Bytes));
    }

    private static DeployComputer DeployComputerFrom(LdapRow row, Client? client, bool isOnline, InstallLogRead? log)
    {
        var flags = row.Number("userAccountControl") ?? 0;
        return new DeployComputer(
            CommonName(row),
            row.Text("operatingSystem"),
            (flags & DomainController) != 0,
            FileTime(row.Number("lastLogonTimestamp")),
            DeployState(client, log),
            client?.Version,
            client?.LastSeen,
            isOnline,
            log,
            client is null ? InstallLog.Advice(log) : null);
    }

    private static string DeployState(Client? client, InstallLogRead? log)
    {
        if (client is not null)
        {
            return client.Approved is null ? "pending" : "installed";
        }

        return log is { Status: not null and not 0 } ? "failed" : "none";
    }

    private static bool IsDisabled(LdapRow row) => ((row.Number("userAccountControl") ?? 0) & Disabled) != 0;

    private static string CommonName(LdapRow row) => row.Text("cn") ?? Ldap.Name(row.Dn);

    private static string LogKey(string computer) => computer.ToUpperInvariant();

    private async Task<LdapRow> FindDeployComputer(string? typed, CancellationToken stop)
    {
        var name = (typed ?? "").Trim().TrimEnd('$');
        if (name.Length == 0)
        {
            throw new ToolProblem("Select a computer.");
        }

        using var ldap = await Open(stop);
        var filter = $"(&(objectCategory=computer)(sAMAccountName={ActiveDirectory.Escape(name)}$))";
        var rows = await ldap.Find(ldap.BaseDn, filter, true, DeployAttributes, 1, stop);
        return rows.FirstOrDefault()
            ?? throw new ToolProblem($"The computer {name} no longer exists in Active Directory.", StatusCodes.Status404NotFound);
    }

    private async Task<RemoteFileEnd?> ReadLogFile(string name, string host, GpoLogin login, CancellationToken stop)
    {
        var settings = Ready();
        if (settings.ReadOnly && !login.Given)
        {
            throw new GpoNeedsLogin(NeedsLocalAdmin);
        }

        var (user, password) = SysvolLogin(settings, login);
        try
        {
            return await Remote.ReadEnd($@"\\{host}\ADMIN$\{InstallLog.File}", InstallLog.MostBytes, user, password, stop);
        }
        catch (UnauthorizedAccessException) when (!login.Given)
        {
            throw new GpoNeedsLogin($"{Product.Title}'s service account is not an administrator on {name}. {NeedsLocalAdmin}");
        }
        catch (UnauthorizedAccessException)
        {
            throw new ToolProblem($"Access denied. {Ldap.Account(user)} is not an administrator on {name}.", StatusCodes.Status403Forbidden);
        }
        catch (IOException e)
        {
            throw new ToolProblem($"Could not connect to {name}: {e.Message.TrimEnd('.', ' ')}. "
                + "The computer must be turned on, with File and Printer Sharing allowed through its firewall.");
        }
    }

    private void KeepLog(string computer, InstallLogRead log)
    {
        lock (deploy.Gate)
        {
            // a new list every time, somebody could be reading the old one
            var saved = deploy.Read();
            var logs = new Dictionary<string, InstallLogRead>(saved.Logs ?? []) { [LogKey(computer)] = log };
            saved.Logs = logs
                .OrderByDescending(kept => kept.Value.Read)
                .Take(MostLogs)
                .ToDictionary();
            deploy.Save(saved);
        }
    }
}
