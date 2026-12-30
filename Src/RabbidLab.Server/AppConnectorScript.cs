using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RabbidLab.Server;

/// <summary>
/// any app at all, over PowerShell scripts an admin puts in a folder under Connectors in the data folder.
/// the console only picks a folder by name, it never uploads or changes a script, because these run as the service.
///   Read.ps1              prints { "accounts": [{ id, name, email, login, active }], "groups": [{ id, name, type, members: [account id] }] }
///   New-Account.ps1       -Username -Name -Email -First -Last, prints the id of the new account
///   Add-Member.ps1        -Group -Account
///   Remove-Member.ps1     -Group -Account
///   Disable-Account.ps1   -Account
/// the secret is in $env:RABBIDLAB_SECRET, and an exit code other than 0 means it failed
/// </summary>
public sealed partial class ScriptConnector(DataFolder folder) : IAppConnector
{
    private const string ReadScript = "Read.ps1";
    private const string CreateScript = "New-Account.ps1";
    private const string NotExpected = "Read.ps1 did not print the JSON expected: an object with accounts and groups.";
    private const int LongestReason = 300;
    private static readonly TimeSpan Limit = TimeSpan.FromMinutes(2);
    private static readonly string PowerShell = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");

    public string Kind => "script";
    public string Name => "PowerShell scripts";
    public string About => "Any other app, such as an ERP or a database: your own scripts read its accounts and groups and make the changes.";
    public string Account => "account";
    public string Group => "group";
    public bool CanCreate => true;

    public IReadOnlyList<ConnectorField> Fields { get; } =
    [
        new("folder", "Scripts folder", "A folder name under Connectors in the data folder, such as Syspro"),
        new("secret", "Secret for the scripts (optional)", "Given to the scripts as $env:RABBIDLAB_SECRET", Secret: true),
    ];

    public string? Bad(AppLink link)
    {
        if (!OperatingSystem.IsWindows())
        {
            return "Script connectors run Windows PowerShell, which this server does not have.";
        }

        if (!FolderName().IsMatch(link["folder"]))
        {
            return "Enter the folder's name: letters, numbers, spaces, - and _ only.";
        }

        var scripts = ScriptsOf(link);
        return File.Exists(Path.Combine(scripts, ReadScript))
            ? null
            : $"There is no Read.ps1 in {scripts}. An administrator of this server puts the scripts there.";
    }

    public async Task<AppSnapshot> Read(AppLink link, CancellationToken stop)
    {
        var printed = AppHttp.Parse(await Run(link, ReadScript, stop));
        if (printed is not { ValueKind: JsonValueKind.Object } answer)
        {
            throw new AppProblem(NotExpected);
        }

        return new AppSnapshot(
            [.. ListIn(answer, "accounts").Where(account => account.Value("id").Length > 0).Select(ToAccount)],
            [.. ListIn(answer, "groups").Where(group => group.Value("id").Length > 0).Select(ToGroup)]);
    }

    public async Task<string> Create(AppLink link, AppPerson who, CancellationToken stop)
    {
        var printed = await Run(
            link,
            CreateScript,
            stop,
            ("Username", who.Username),
            ("Name", who.Name),
            ("Email", who.Email),
            ("First", who.First),
            ("Last", who.Last));

        // the id is the last line, scripts like to chat before it
        var id = printed.Split('\n')[^1].Trim();
        return id.Length > 0 ? id : throw new AppProblem("New-Account.ps1 did not print the new account's id.");
    }

    public Task AddMember(AppLink link, AppGroup group, AppAccount account, CancellationToken stop) =>
        Run(link, "Add-Member.ps1", stop, ("Group", group.Id), ("Account", account.Id));

    public Task RemoveMember(AppLink link, AppGroup group, AppAccount account, CancellationToken stop) =>
        Run(link, "Remove-Member.ps1", stop, ("Group", group.Id), ("Account", account.Id));

    public Task Disable(AppLink link, AppAccount account, CancellationToken stop) =>
        Run(link, "Disable-Account.ps1", stop, ("Account", account.Id));

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9 _-]{0,39}$")]
    private static partial Regex FolderName();

    [DllImport("kernel32.dll")]
    private static extern uint GetOEMCP();

    private string ScriptsOf(AppLink link) => Path.Combine(folder.Path, "Connectors", link["folder"]);

    private async Task<string> Run(AppLink link, string script, CancellationToken stop, params (string Name, string Value)[] arguments)
    {
        if (Bad(link) is { } bad)
        {
            throw new AppProblem(bad);
        }

        var path = Path.Combine(ScriptsOf(link), script);
        if (!File.Exists(path))
        {
            throw new AppProblem($"The connector has no {script}.");
        }

        using var process = Process.Start(StartOf(link, path, arguments)) ?? throw new AppProblem("PowerShell could not be started.");
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
        limit.CancelAfter(Limit);
        try
        {
            var output = process.StandardOutput.ReadToEndAsync(limit.Token);
            var error = process.StandardError.ReadToEndAsync(limit.Token);
            await process.WaitForExitAsync(limit.Token);
            if (process.ExitCode != 0)
            {
                var reason = AppJson.FirstOf((await error).Trim(), (await output).Trim());
                var why = reason.Length > 0 ? $": {reason[..Math.Min(reason.Length, LongestReason)]}" : ".";
                throw new AppProblem($"{script} failed (exit code {process.ExitCode}){why}");
            }

            return (await output).Trim();
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            stop.ThrowIfCancellationRequested();
            throw new AppProblem($"{script} did not finish in {Limit.TotalMinutes:0} minutes and was stopped.");
        }
    }

    private static ProcessStartInfo StartOf(AppLink link, string path, (string Name, string Value)[] arguments)
    {
        // a service has no console, and without this every accent comes back as junk
        var encoding = CodePagesEncodingProvider.Instance.GetEncoding((int) GetOEMCP()) ?? Encoding.UTF8;
        var start = new ProcessStartInfo(PowerShell, ["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", path])
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = encoding,
            StandardErrorEncoding = encoding,
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetDirectoryName(path),
        };

        // each value is an argument of its own, so nothing in a name can turn into part of the command
        foreach (var (name, value) in arguments)
        {
            start.ArgumentList.Add($"-{name}");
            start.ArgumentList.Add(value);
        }

        if (!string.IsNullOrEmpty(link.Secret))
        {
            start.Environment["RABBIDLAB_SECRET"] = link.Secret;
        }

        return start;
    }

    // ConvertTo-Json turns a list of one into the thing itself, better to complain than to lose it
    private static IEnumerable<JsonElement> ListIn(JsonElement element, string name)
    {
        if (element.At(name) is { ValueKind: not (JsonValueKind.Array or JsonValueKind.Null) })
        {
            throw new AppProblem(NotExpected);
        }

        return element.Items(name);
    }

    private static AppAccount ToAccount(JsonElement account)
    {
        var id = account.Value("id");
        return new AppAccount
        {
            Id = id,
            Name = AppJson.FirstOf(account.Value("name"), id),
            Email = account.Value("email"),
            Login = AppJson.FirstOf(account.Value("login"), id),
            Active = !account.IsFalse("active"),
        };
    }

    private static AppGroup ToGroup(JsonElement group)
    {
        var id = group.Value("id");
        return new AppGroup
        {
            Id = id,
            Name = AppJson.FirstOf(group.Value("name"), id),
            Type = AppJson.FirstOf(group.Value("type"), "Group"),
            Members = [.. ListIn(group, "members").Select(member => member.Value()).Where(member => member.Length > 0)],
        };
    }
}
