using System.Collections.Concurrent;

namespace RabbidLab.Server;

/// <summary>Domain health, On each computer. DCs are read over the network and kept for 6 hours, the rest comes from the clients</summary>
public sealed class DcSettings(
    DataFolder folder,
    IAuditDirectory directory,
    IHardeningComputers computers,
    IDcProbe probe,
    TimeProvider clock,
    ILogger<DcSettings> log)
{
    private const int AtOnce = 15;
    private static readonly TimeSpan Stale = TimeSpan.FromHours(6);

    private readonly JsonFile<DcReadingsFile> file = folder.Json<DcReadingsFile>("dc-settings.json", JsonStyle.Indented);
    private readonly SemaphoreSlim oneRead = new(1, 1);
    private volatile bool reading;

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    /// <summary>server or pc, going by its Windows</summary>
    public static string KindOf(string? os) =>
        os?.Contains("Server", StringComparison.OrdinalIgnoreCase) == true ? "server" : "pc";

    /// <summary>every setting with its value on each computer. again reads the DCs first, only those in only when given</summary>
    public async Task<object> View(bool again, IReadOnlyCollection<string>? only, CancellationToken stop)
    {
        var login = await directory.AuditLogin(stop);
        if (login is not null && again)
        {
            await Read(login, only, stop);
        }

        var dcs = KnownDcs(login);
        if (login is not null && !reading && IsOutdated(dcs, login))
        {
            // set here already, so the page knows to ask again soon
            reading = true;
            _ = Task.Run(() => ReadInBackground(login), CancellationToken.None);
        }

        List<DcReading> all = [.. dcs, .. FromClients(login, dcs)];
        return new
        {
            settings = DcSettingList.All.Select(setting => Row(setting, all)),
            computers = all.Select(computer => new
            {
                computer.Name,
                computer.Kind,
                computer.Site,
                At = computer.At == default ? (DateTime?) null : computer.At,
            }),
            reading,
            account = login is not null,
            user = login?.User,
            windows = OperatingSystem.IsWindows(),
            paths = NetworkDcProbe.RegistryPaths,
        };
    }

    private static object Row(DcSetting setting, List<DcReading> all) => new
    {
        setting.Key,
        setting.Name,
        setting.Severity,
        setting.Recommended,
        setting.ReadFrom,
        setting.Gpo,
        setting.Path,
        setting.Policy,
        setting.SetTo,
        setting.About,
        setting.Kinds,
        values = all
            .Where(computer => setting.Kinds.Contains(computer.Kind))
            .ToDictionary(
                computer => computer.Name,
                computer => computer.Values.GetValueOrDefault(setting.Key) ?? new DcValue("Not read yet", null)),
    };

    private List<DcReading> KnownDcs(AuditLogin? login) =>
        [.. file.Read().Dcs.Where(dc => dc.Kind == "dc" && (login is null || IsInDomain(dc, login)))];

    private bool IsOutdated(List<DcReading> dcs, AuditLogin login) =>
        dcs.Count < login.Dcs.Count || dcs.Any(dc => Now - dc.At > Stale);

    // a DC with the client is still read over the network
    private List<DcReading> FromClients(AuditLogin? login, List<DcReading> dcs)
    {
        var dcNames = dcs.Select(dc => dc.Name)
            .Concat(login?.Dcs.Select(dc => dc.Name) ?? [])
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return
        [
            .. computers.List()
                .Where(computer => !dcNames.Contains(computer.Name))
                .Select(ClientHardening.Read)
                // a reinstalled PC is in Devices twice, the newest one counts
                .GroupBy(computer => computer.Name, StringComparer.OrdinalIgnoreCase)
                .Select(same => same.MaxBy(computer => computer.At)!)
                .OrderBy(computer => computer.Kind == "server" ? 0 : 1)
                .ThenBy(computer => computer.Name, StringComparer.OrdinalIgnoreCase),
        ];
    }

    private async Task ReadInBackground(AuditLogin login)
    {
        try
        {
            await Read(login, null, CancellationToken.None);
        }
        catch (Exception problem)
        {
            log.LogWarning(problem, "Could not read the domain controllers' security settings");
        }
    }

    private async Task Read(AuditLogin login, IReadOnlyCollection<string>? only, CancellationToken stop)
    {
        await oneRead.WaitAsync(stop);
        reading = true;
        try
        {
            var picked = login.Dcs.Where(dc => only is not { Count: > 0 } || only.Contains(dc.Name, StringComparer.OrdinalIgnoreCase));
            var read = new ConcurrentBag<DcReading>();
            var options = new ParallelOptions { MaxDegreeOfParallelism = AtOnce, CancellationToken = stop };
            await Parallel.ForEachAsync(picked, options, async (dc, token) => read.Add(await ReadDc(dc, login, token)));
            Save(login, [.. read]);
        }
        finally
        {
            reading = false;
            oneRead.Release();
        }
    }

    private async Task<DcReading> ReadDc(SyncDc dc, AuditLogin login, CancellationToken stop)
    {
        Dictionary<string, DcValue> values;
        try
        {
            values = await probe.Read(dc, login, stop);
        }
        catch (Exception problem) when (problem is not OperationCanceledException)
        {
            log.LogWarning(problem, "Could not read the security settings on {Dc}", dc.Name);
            var text = $"{dc.Name} could not be read: {problem.Message.Trim().TrimEnd('.')}.";
            values = DcSettingList.AllAs(DcValue.Unread(text, "error"));
        }

        return new DcReading
        {
            Name = dc.Name,
            Kind = "dc",
            Site = dc.Site,
            At = Now,
            Values = DcSettingList.OnlyFor("dc", values),
        };
    }

    // the others keep what they had, DCs that left the domain go
    private void Save(AuditLogin login, List<DcReading> read)
    {
        lock (file.Gate)
        {
            var kept = KnownDcs(login).Where(dc => !read.Exists(other => IsSame(other.Name, dc.Name)));
            file.Save(new DcReadingsFile
            {
                Dcs = [.. kept.Concat(read).OrderBy(dc => dc.Name, StringComparer.OrdinalIgnoreCase)],
            });
        }
    }

    private static bool IsInDomain(DcReading dc, AuditLogin login) => login.Dcs.Any(other => IsSame(other.Name, dc.Name));

    private static bool IsSame(string name, string other) => string.Equals(name, other, StringComparison.OrdinalIgnoreCase);
}
