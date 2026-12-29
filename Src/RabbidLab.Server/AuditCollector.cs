using System.Text.Json;

namespace RabbidLab.Server;

/// <summary>reads every domain controller's Security log every few minutes, from where it stopped last time</summary>
public sealed class AuditCollector(
    IAuditDirectory directory,
    ISecurityLog logs,
    AuditStore store,
    SettingsStore settings,
    DataFolder folder,
    TimeProvider clock,
    ILogger<AuditCollector> log) : BackgroundService
{
    private const int EventsPerRead = 2000;
    private const int ReadsPerRound = 5;
    private const int MostTicketQuestions = 200;
    private const int MostTickets = 200;

    private static readonly TimeSpan Every = TimeSpan.FromMinutes(3);
    private static readonly TimeSpan Settled = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan StillFresh = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan LongestRead = TimeSpan.FromMinutes(2);

    private readonly JsonFile<AuditStateFile> file = folder.Json<AuditStateFile>("ad-audit-state.json", JsonStyle.Indented);
    private readonly SemaphoreSlim gate = new(1, 1);

    // empty for somebody without one, so we don't keep asking
    private readonly Dictionary<string, string> displayNames = new(StringComparer.OrdinalIgnoreCase);
    private DateTime namesCleared;
    private DateTime lastRound;

    /// <summary>the alerts listen here</summary>
    public event Action<IReadOnlyList<SecurityEvent>>? Seen;

    public int KeepDays => ToKeepDays(settings.Current.AuditDays);

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public static int ToKeepDays(int days) => days is 30 or 90 or 365 ? days : 90;

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        try
        {
            while (!stop.IsCancellationRequested)
            {
                await TryRound(stop);
                await Task.Delay(Every, clock, stop);
            }
        }
        catch (OperationCanceledException)
        {
            // shutting down
        }
    }

    private async Task TryRound(CancellationToken stop)
    {
        try
        {
            await Round(stop);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            log.LogWarning(e, "Reading the domain controllers' Security logs failed");
        }
    }

    public IReadOnlyList<(string Name, AuditDcState State)> Dcs() =>
        [.. file.Read().Dcs.OrderBy(dc => dc.Key, StringComparer.OrdinalIgnoreCase).Select(dc => (dc.Key, dc.Value))];

    /// <summary>onlyIfStale is for Refresh, so clicking it ten times reads once</summary>
    public async Task Round(CancellationToken stop, bool onlyIfStale = false)
    {
        await gate.WaitAsync(stop);
        try
        {
            if (onlyIfStale && Now - lastRound < StillFresh)
            {
                return;
            }

            try
            {
                await ReadAll(stop);
            }
            finally
            {
                lastRound = Now;
            }
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task ReadAll(CancellationToken stop)
    {
        store.Prune(KeepDays);
        if (await directory.AuditLogin(stop) is not { } login)
        {
            return;
        }

        // nothing gets changed on a read-only one
        login = login with { Dcs = [.. login.Dcs.Where(dc => !dc.ReadOnly)] };
        var saved = Copy(file.Read());
        RemoveGone(saved, login.Dcs);
        foreach (var dc in login.Dcs)
        {
            if (!saved.Dcs.TryGetValue(dc.Name, out var state))
            {
                state = new AuditDcState();
                saved.Dcs[dc.Name] = state;
            }

            if (state.NextTry > Now)
            {
                continue;
            }

            await TryReadDc(dc, login, state, stop);
            Save(saved);
        }
    }

    // the page can be reading the one in memory, so that one never changes
    private void Save(AuditStateFile state) => file.Save(Copy(state));

    private static AuditStateFile Copy(AuditStateFile state) =>
        JsonSerializer.Deserialize<AuditStateFile>(JsonSerializer.Serialize(state, JsonStyle.Indented), JsonStyle.Indented)!;

    private void RemoveGone(AuditStateFile state, IReadOnlyList<SyncDc> dcs)
    {
        var gone = state.Dcs.Keys.Where(name => !dcs.Any(dc => dc.Name.Equals(name, StringComparison.OrdinalIgnoreCase))).ToList();
        if (gone.Count == 0)
        {
            return;
        }

        gone.ForEach(name => state.Dcs.Remove(name));
        Save(state);
    }

    private async Task TryReadDc(SyncDc dc, AuditLogin login, AuditDcState state, CancellationToken stop)
    {
        try
        {
            await ReadDc(dc, login, state, stop);
            state.State = AuditDcState.Read;
            state.Problem = null;
            state.Fails = 0;
            state.NextTry = null;
            state.FirstRead ??= Now;
            state.LastRead = Now;
        }
        catch (SecurityLogProblem e)
        {
            SetProblem(state, e.State, e.Message);
        }
        catch (TimeoutException)
        {
            SetProblem(state, "unreachable", $"{dc.Name} did not answer within 2 minutes.");
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            log.LogWarning(e, "Reading the Security log on {Dc} failed", dc.Name);
            SetProblem(state, "error", $"The Security log on {dc.Name} could not be read: {e.Message.Trim().TrimEnd('.')}.");
        }
    }

    private void SetProblem(AuditDcState state, string kind, string problem)
    {
        state.Fails++;
        state.State = kind;
        state.Problem = problem;

        // 3, 6, 12, 24, 48 minutes, then every hour
        var minutes = kind == "unsupported" ? 60 : Math.Min(60, 3 * Math.Pow(2, Math.Min(state.Fails - 1, 5)));
        state.NextTry = Now.AddMinutes(minutes);
    }

    private async Task ReadDc(SyncDc dc, AuditLogin login, AuditDcState state, CancellationToken stop)
    {
        for (var read = 0; read < ReadsPerRound; read++)
        {
            var since = state.LastAt ?? Now.AddDays(-KeepDays);
            var question = new LogQuestion(dc.Host, SecurityQueries.NewEvents(state.Last, since), EventsPerRead);
            var answer = await Ask(login, question, stop);
            var isFull = answer.Count >= EventsPerRead;
            var events = ToEvents(answer, dc).OrderBy(entry => entry.Record).ToList();
            var finished = DropUnfinished(events, isFull);
            if (finished.Count == 0)
            {
                await CheckCleared(dc, login, state, stop);
                return;
            }

            store.Add(await AddNames(AuditEntries.From(finished), stop));
            Announce([.. finished, .. await FindTickets(finished, login, stop)]);
            state.Last = finished[^1].Record;
            state.LastAt = finished.Max(entry => entry.At);
            if (!isFull || finished.Count < events.Count)
            {
                return;
            }
        }
    }

    private Task<IReadOnlyList<string>> Ask(AuditLogin login, LogQuestion question, CancellationToken stop) =>
        logs.Read(login, question, stop).WaitAsync(LongestRead, stop);

    private static IEnumerable<SecurityEvent> ToEvents(IEnumerable<string> answer, SyncDc dc) =>
        answer.Select(xml => SecurityEvent.Parse(xml, dc.Name)).OfType<SecurityEvent>();

    // the last operation may still be getting written, so it waits for the next read
    private List<SecurityEvent> DropUnfinished(List<SecurityEvent> events, bool isFull)
    {
        if (events.Count == 0 || (!isFull && Now - events[^1].At >= Settled))
        {
            return events;
        }

        var last = events[^1].Operation;
        var finished = events.FindLastIndex(entry => entry.Operation != last) + 1;
        if (finished > 0)
        {
            return events[..finished];
        }

        // one operation filled the whole read, waiting won't help
        return isFull ? events : [];
    }

    // quiet for an hour, maybe somebody cleared the log and the numbers started over
    private async Task CheckCleared(SyncDc dc, AuditLogin login, AuditDcState state, CancellationToken stop)
    {
        if (state.Last == 0 || state.LastAt is not { } lastAt || Now - state.Checked < TimeSpan.FromHours(1))
        {
            return;
        }

        state.Checked = Now;
        var question = new LogQuestion(dc.Host, SecurityQueries.Cleared(state.Last, lastAt), 1);
        if ((await Ask(login, question, stop)).Count > 0)
        {
            state.Last = 0;
        }
    }

    private sealed record TicketSpan(string Address, DateTime From, DateTime To);

    // the service tickets tell which computer somebody really signed in on
    private async Task<List<SecurityEvent>> FindTickets(List<SecurityEvent> events, AuditLogin login, CancellationToken stop)
    {
        var tickets = new List<SecurityEvent>();
        foreach (var span in ToSpans(events).Take(MostTicketQuestions))
        {
            var from = span.From - SecurityQueries.Near;
            var to = span.To + SecurityQueries.Near;
            if (SecurityQueries.Tickets(span.Address, from, to) is not { } query)
            {
                continue;
            }

            foreach (var dc in login.Dcs)
            {
                tickets.AddRange(await TryTickets(dc, login, query, stop));
            }
        }

        return tickets;
    }

    private async Task<List<SecurityEvent>> TryTickets(SyncDc dc, AuditLogin login, string query, CancellationToken stop)
    {
        try
        {
            return [.. ToEvents(await Ask(login, new LogQuestion(dc.Host, query, MostTickets), stop), dc)];
        }
        catch (Exception e) when (e is SecurityLogProblem or TimeoutException)
        {
            // the alert just won't know the computer
            return [];
        }
    }

    // sign-ins from one address close together make one question
    private static List<TicketSpan> ToSpans(List<SecurityEvent> events)
    {
        var spans = new List<TicketSpan>();
        var signIns = events
            .Where(IsPersonSignIn)
            .Select(entry => (Address: entry.Get("IpAddress")!, entry.At))
            .OrderBy(signIn => signIn.Address, StringComparer.Ordinal)
            .ThenBy(signIn => signIn.At);
        foreach (var (address, at) in signIns)
        {
            if (spans.Count > 0 && spans[^1].Address == address && at - spans[^1].To <= SecurityQueries.Near)
            {
                spans[^1] = spans[^1] with { To = at };
            }
            else
            {
                spans.Add(new TicketSpan(address, at, at));
            }
        }

        return spans;
    }

    // computers end in $
    private static bool IsPersonSignIn(SecurityEvent entry) =>
        entry.Id == SecurityQueries.FirstTicket
        && (entry.Get("Status") ?? "0x0") == "0x0"
        && entry.Get("TargetUserName") is { } user
        && !user.EndsWith('$')
        && entry.Get("IpAddress") is not null;

    private async Task<List<AuditEntry>> AddNames(List<AuditEntry> entries, CancellationToken stop)
    {
        // people get renamed, so ask again every day
        if (Now - namesCleared > TimeSpan.FromDays(1))
        {
            displayNames.Clear();
            namesCleared = Now;
        }

        var unknown = entries
            .Select(entry => entry.Account)
            .OfType<string>()
            .Select(Ldap.Account)
            .Where(username => !username.EndsWith('$') && !displayNames.ContainsKey(username))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (unknown.Count > 0)
        {
            await LookUpNames(unknown, stop);
        }

        return [.. entries.Select(entry => NameOf(entry) is { Length: > 0 } name ? entry with { ByName = name } : entry)];
    }

    private string? NameOf(AuditEntry entry) =>
        entry.Account is null ? null : displayNames.GetValueOrDefault(Ldap.Account(entry.Account));

    private async Task LookUpNames(List<string> usernames, CancellationToken stop)
    {
        try
        {
            foreach (var (username, name) in await directory.DisplayNames(usernames, stop))
            {
                displayNames[username] = name;
            }
        }
        catch (Exception e) when (e is DirectoryProblem or ToolProblem or LdapRefused)
        {
            // the username will do
        }

        foreach (var username in usernames)
        {
            displayNames.TryAdd(username, "");
        }
    }

    private void Announce(IReadOnlyList<SecurityEvent> events)
    {
        try
        {
            Seen?.Invoke(events);
        }
        catch (Exception e)
        {
            log.LogWarning(e, "Something listening for Security log events failed");
        }
    }
}
