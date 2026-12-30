namespace RabbidLab.Server;

/// <summary>who gets a new client and when: three workstations, the rest a day later, then servers, domain controllers last</summary>
public sealed class ClientRollout(DataFolder folder, TimeProvider clock, Clients clients)
{
    public const string Updating = "updating";
    public const string Turn = "turn";
    public const string Stopped = "stopped";
    public const string Back = "back";
    public const string Missing = "missing";

    /// <summary>how many workstations get it first</summary>
    public const int First = 3;

    public static readonly TimeSpan Rest = TimeSpan.FromDays(1);
    public static readonly TimeSpan SteadyAfter = TimeSpan.FromMinutes(30);

    /// <summary>offered this long ago and never seen with it counts as missing</summary>
    public static readonly TimeSpan Late = TimeSpan.FromHours(1);

    // nobody waits for a computer that's been off this long
    private static readonly TimeSpan Around = TimeSpan.FromDays(3);

    private const int Workstation = 0;
    private const int Server = 1;
    private const int Controller = 2;

    private readonly JsonFile<RolloutFile> file = folder.Json<RolloutFile>("client-rollout.json", JsonStyle.Indented);
    private readonly DateTime started = clock.GetUtcNow().UtcDateTime;

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    /// <summary>the version to name in a check-in reply, its own when it has to wait. missing is set once, when lost computers stop the update</summary>
    public string? VersionFor(Client client, string? failed, out int? missing)
    {
        missing = null;
        lock (file.Gate)
        {
            var rollout = Current();
            var take = rollout.Takes.Find(t => t.Client == client.Id);
            var isBehind = IsBehind(client.Version);
            if (!isBehind && rollout.Takes.TrueForAll(t => t.Steady))
            {
                return Product.ClientVersion;
            }

            var hasChanged = isBehind ? NoteWentBack(rollout, take, client, failed) : NoteUpdated(take);
            var working = WorkingComputers();
            if (rollout.RestAt is null && FirstOnesWork(rollout, working))
            {
                rollout.RestAt = Now + Rest;
                hasChanged = true;
            }

            var gone = MissingIds(rollout, working);
            var hasLost = gone.Count >= TooManyMissing(rollout, working.Count);
            if (hasLost != rollout.Told)
            {
                rollout.Told = hasLost;
                hasChanged = true;
                missing = hasLost ? gone.Count : null;
            }

            var getsNewest = !isBehind || take is { Asked: true };
            if (!getsNewest && !hasLost && !rollout.Takes.Exists(t => t.Back))
            {
                if (take is null && working.ContainsKey(client.Id) && IsItsTurn(client, rollout, working, gone))
                {
                    take = new RolloutTake { Client = client.Id, Offered = Now };
                    rollout.Takes.Add(take);
                    hasChanged = true;
                }

                getsNewest = take is not null;
            }

            if (hasChanged)
            {
                file.Save(rollout);
            }

            return getsNewest ? Product.ClientVersion : client.Version;
        }
    }

    /// <summary>Update the client was used on these, they get it now whatever the rollout is doing</summary>
    public void Ask(IEnumerable<Client> computers)
    {
        lock (file.Gate)
        {
            var rollout = Current();
            foreach (var client in computers.Where(c => IsBehind(c.Version)))
            {
                var take = rollout.Takes.Find(t => t.Client == client.Id);
                if (take is null)
                {
                    take = new RolloutTake { Client = client.Id };
                    rollout.Takes.Add(take);
                }

                take.Offered = Now;
                take.Asked = true;
            }

            file.Save(rollout);
        }
    }

    /// <summary>what each computer's update is doing, null when there's nothing to say</summary>
    public Func<Client, string?> View()
    {
        lock (file.Gate)
        {
            var rollout = Current();
            var working = WorkingComputers();
            var gone = MissingIds(rollout, working);
            var takes = rollout.Takes.ToDictionary(t => t.Client, t => (t.Back, t.Asked));
            var isStopped = rollout.Takes.Exists(t => t.Back) || gone.Count >= TooManyMissing(rollout, working.Count);

            return client =>
            {
                if (client.Approved is null || !IsBehind(client.Version))
                {
                    return null;
                }

                if (!takes.TryGetValue(client.Id, out var take))
                {
                    return isStopped ? Stopped : Turn;
                }

                if (take.Back)
                {
                    return Back;
                }

                if (gone.Contains(client.Id))
                {
                    return Missing;
                }

                return isStopped && !take.Asked ? Stopped : Updating;
            };
        }
    }

    /// <summary>older than the client this server has</summary>
    public static bool IsBehind(string? version) =>
        Version.TryParse(version, out var theirs) && Version.TryParse(Product.ClientVersion, out var ours) && theirs < ours;

    private RolloutFile Current()
    {
        var rollout = file.Read();
        if (rollout.Version != Product.ClientVersion)
        {
            rollout.Version = Product.ClientVersion;
            rollout.RestAt = null;
            rollout.Takes = [];
            rollout.Told = false;
        }

        return rollout;
    }

    private bool NoteUpdated(RolloutTake? take)
    {
        if (take is null or { Steady: true })
        {
            return false;
        }

        var isFirstTime = take.On is null;
        take.On ??= Now;
        if (Now - take.On < SteadyAfter)
        {
            return isFirstTime;
        }

        take.Steady = true;
        take.Back = false;
        return true;
    }

    // failed is the version its client says it went back from
    private bool NoteWentBack(RolloutFile rollout, RolloutTake? take, Client client, string? failed)
    {
        if (failed != Product.ClientVersion && take is null or { On: null })
        {
            return false;
        }

        if (take is null)
        {
            take = new RolloutTake { Client = client.Id, Offered = Now };
            rollout.Takes.Add(take);
        }

        var isNews = !take.Back || take.On is not null;
        take.Back = true;
        take.On = null;
        take.Steady = false;
        return isNews;
    }

    private Dictionary<string, Client> WorkingComputers() =>
        clients.All().Where(c => c.Approved is not null && !c.Fresh).ToDictionary(c => c.Id);

    // workstations, or servers where there are none
    private List<Client> FirstComputers(RolloutFile rollout, Dictionary<string, Client> working)
    {
        var tookIt = rollout.Takes.Select(t => t.Client).ToHashSet();
        var stages = working.Values
            .Where(c => Now - c.LastSeen < Around && (tookIt.Contains(c.Id) || IsBehind(c.Version)))
            .GroupBy(Stage);
        return stages.MinBy(s => s.Key)?.ToList() ?? [];
    }

    private static int Needed(List<Client> firstComputers)
    {
        if (firstComputers.Count == 0)
        {
            return 0;
        }

        return Stage(firstComputers[0]) == Workstation ? Math.Min(First, firstComputers.Count) : 1;
    }

    private bool FirstOnesWork(RolloutFile rollout, Dictionary<string, Client> working)
    {
        var firstComputers = FirstComputers(rollout, working);
        var steady = firstComputers.Count(c => rollout.Takes.Exists(t => t.Client == c.Id && t.Steady));
        return firstComputers.Count > 0 && steady >= Needed(firstComputers);
    }

    private bool IsItsTurn(Client client, RolloutFile rollout, Dictionary<string, Client> working, HashSet<string> gone)
    {
        if (rollout.RestAt is not { } restAt)
        {
            return IsOneOfTheFirst(client, rollout, working, gone);
        }

        var stage = Stage(client);
        if (Now < (stage == Workstation ? restAt : restAt + Rest))
        {
            return false;
        }

        if (stage == Controller)
        {
            // one at a time, the next one waits until this one works
            return !rollout.Takes.Exists(t => !t.Steady && working.TryGetValue(t.Client, out var other) && Stage(other) == Controller);
        }

        return rollout.Takes.Count(t => !t.Steady && !gone.Contains(t.Client)) < Math.Max(10, working.Count / 10);
    }

    private bool IsOneOfTheFirst(Client client, RolloutFile rollout, Dictionary<string, Client> working, HashSet<string> gone)
    {
        var firstComputers = FirstComputers(rollout, working);
        var needed = Needed(firstComputers);

        // one that's switched off before it proved anything makes room for another
        bool IsTrying(RolloutTake take) =>
            take.Steady || (!gone.Contains(take.Client) && Now - (take.On ?? take.Offered) < 2 * SteadyAfter + Late);

        var trying = firstComputers.Count(c => rollout.Takes.Exists(t => t.Client == c.Id && IsTrying(t)));

        // twice as many at most, a client that dies after one check-in can't work its way through everybody
        var hasRoom = rollout.Takes.Count(t => !t.Steady) < 2 * needed;
        return hasRoom && trying < needed && firstComputers.Exists(c => c.Id == client.Id);
    }

    private static int Stage(Client client) => DeviceGroups.Auto(client) switch
    {
        DeviceGroups.Controllers => Controller,
        DeviceGroups.Servers => Server,
        _ => Workstation,
    };

    // the time this server was off itself doesn't count
    private HashSet<string> MissingIds(RolloutFile rollout, Dictionary<string, Client> working)
    {
        bool IsMissing(RolloutTake take)
        {
            var since = take.On ?? take.Offered;
            var quiet = Now - (since > started ? since : started);
            return quiet >= (take.On is null ? Late : Around);
        }

        return [.. rollout.Takes.Where(t => !t.Steady && !t.Back && working.ContainsKey(t.Client) && IsMissing(t)).Select(t => t.Client)];
    }

    // a few computers are always off at the wrong moment, one missing isn't enough
    private static int TooManyMissing(RolloutFile rollout, int computers) => rollout.RestAt is null ? 2 : 3 + computers / 50;
}
