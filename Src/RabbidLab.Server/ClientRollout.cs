using System.Text.Json;

namespace RabbidLab.Server;

/// <summary>One computer's update to the newest client: when it was offered, when it first checked in with it, and how it went.</summary>
public sealed class RolloutTake
{
    public string Client { get; set; } = "";
    public DateTime Offered { get; set; }
    public DateTime? On { get; set; }

    /// <summary>It still checked in with the new client half an hour after getting it.</summary>
    public bool Steady { get; set; }

    /// <summary>It went back to the client it had.</summary>
    public bool Back { get; set; }

    /// <summary>Someone used Update the client for it.</summary>
    public bool Asked { get; set; }
}

public sealed class RolloutFile
{
    /// <summary>The client version these takes are for. A newer one starts from the beginning.</summary>
    public string? Version { get; set; }

    /// <summary>When the rest of the workstations may update; null while the first ones are still trying it.</summary>
    public DateTime? RestAt { get; set; }

    public List<RolloutTake> Takes { get; set; } = [];

    /// <summary>Computers went missing with this version, and that was logged.</summary>
    public bool Told { get; set; }
}

/// <summary>
/// Decides which computers get a new client, and when. Three workstations first, the other workstations a day later, servers a day after that, domain controllers last and one at a time.
/// It stops when a computer goes back to its old client, or when several don't return after the update. A client installs whatever newer version its check-in reply names, so a computer that must wait is told its own.
/// </summary>
public sealed class ClientRollout(DataFolder folder, TimeProvider clock, Clients clients)
{
    /// <summary>What a computer's update is doing, for the Computers list: installing it, waiting its turn, kept from it, gone back to its old client, or not back since.</summary>
    public const string Updating = "updating", Turn = "turn", Stopped = "stopped", Back = "back", Missing = "missing";

    /// <summary>How many workstations get a new client first.</summary>
    public const int First = 3;

    public static readonly TimeSpan Rest = TimeSpan.FromDays(1);
    public static readonly TimeSpan SteadyAfter = TimeSpan.FromMinutes(30);

    /// <summary>A computer that hasn't checked in with the new client this long after it was offered counts as missing.</summary>
    public static readonly TimeSpan Late = TimeSpan.FromHours(1);

    // A computer not seen for this long isn't waited for.
    private static readonly TimeSpan Around = TimeSpan.FromDays(3);

    private readonly JsonFile<RolloutFile> file = folder.Json<RolloutFile>("client-rollout.json", JsonStyle.Indented);
    private readonly DateTime started = clock.GetUtcNow().UtcDateTime;

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    /// <summary>The client version to name in this computer's check-in reply. failed: the version it went back from, as its client says. missing: set once, to how many computers didn't return, when that stops the update.</summary>
    public string? VersionFor(Client c, string? failed, out int? missing)
    {
        missing = null;
        lock (file.Gate)
        {
            var f = Current();
            var take = f.Takes.Find(t => t.Client == c.Id);
            var (changed, latest, behind) = (false, Product.ClientVersion, IsBehind(c.Version));
            if (!behind)
            {
                if (f.Takes.TrueForAll(t => t.Steady))
                {
                    return latest;
                }
                if (take is { Steady: false })
                {
                    changed = take.On is null;
                    take.On ??= Now;
                    if (Now - take.On >= SteadyAfter)
                    {
                        (take.Steady, take.Back, changed) = (true, false, true);
                    }
                }
            }
            else if (failed == latest || take is { On: not null })
            {
                if (take is null)
                {
                    f.Takes.Add(take = new RolloutTake { Client = c.Id, Offered = Now });
                }
                changed = !take.Back || take.On is not null;
                (take.Back, take.On, take.Steady) = (true, null, false);
            }
            var all = Working();
            if (f.RestAt is null && Proven(f, all))
            {
                f.RestAt = Now + Rest;
                changed = true;
            }
            var gone = MissingIds(f, all);
            var lost = gone.Count >= MostMissing(f, all.Count);
            if (lost != f.Told)
            {
                (f.Told, changed) = (lost, true);
                missing = lost ? gone.Count : null;
            }
            var gets = !behind || take is { Asked: true };
            if (!gets && !lost && !f.Takes.Exists(t => t.Back))
            {
                gets = take is not null;
                if (take is null && all.ContainsKey(c.Id) && Its(c, f, all, gone))
                {
                    f.Takes.Add(new RolloutTake { Client = c.Id, Offered = Now });
                    gets = changed = true;
                }
            }
            if (changed)
            {
                file.Save(f);
            }
            return gets ? latest : c.Version;
        }
    }

    /// <summary>Update the client was used for these computers: they get the newest client now, wherever the update is.</summary>
    public void Ask(IEnumerable<Client> on)
    {
        lock (file.Gate)
        {
            var f = Current();
            foreach (var c in on.Where(c => IsBehind(c.Version)))
            {
                var take = f.Takes.Find(t => t.Client == c.Id);
                if (take is null)
                {
                    f.Takes.Add(take = new RolloutTake { Client = c.Id });
                }
                (take.Offered, take.Asked) = (Now, true);
            }
            file.Save(f);
        }
    }

    /// <summary>What each computer's update is doing: Updating, Turn (it waits), Stopped, Back, Missing, or null.</summary>
    public Func<Client, string?> View()
    {
        lock (file.Gate)
        {
            var f = Current();
            var all = Working();
            var gone = MissingIds(f, all);
            var takes = f.Takes.ToDictionary(t => t.Client, t => (t.Back, t.Asked));
            var stopped = f.Takes.Exists(t => t.Back) || gone.Count >= MostMissing(f, all.Count);
            return c => c.Approved is null || !IsBehind(c.Version) ? null
                : !takes.TryGetValue(c.Id, out var take) ? stopped ? Stopped : Turn
                : take.Back ? Back
                : gone.Contains(c.Id) ? Missing
                : stopped && !take.Asked ? Stopped : Updating;
        }
    }

    // The file, begun again when this server has a new client.
    private RolloutFile Current()
    {
        var f = file.Read();
        if (f.Version != Product.ClientVersion)
        {
            (f.Version, f.RestAt, f.Takes, f.Told) = (Product.ClientVersion, null, [], false);
        }
        return f;
    }

    // The approved computers that have checked in at least once.
    private Dictionary<string, Client> Working() => clients.All().Where(c => c.Approved is not null && !c.Fresh).ToDictionary(c => c.Id);

    // The ones that try it first: workstations, or where there are none, servers.
    private List<Client> Tryers(RolloutFile f, Dictionary<string, Client> all)
    {
        var takes = f.Takes.Select(t => t.Client).ToHashSet();
        return [.. all.Values.Where(c => Now - c.LastSeen < Around && (takes.Contains(c.Id) || IsBehind(c.Version))).GroupBy(Stage).OrderBy(g => g.Key).FirstOrDefault() ?? Enumerable.Empty<Client>()];
    }

    private static int Needed(List<Client> tryers) => tryers.Count == 0 ? 0 : Stage(tryers[0]) == 0 ? Math.Min(First, tryers.Count) : 1;

    private bool Proven(RolloutFile f, Dictionary<string, Client> all)
    {
        var tryers = Tryers(f, all);
        return tryers.Count > 0 && tryers.Count(c => f.Takes.Exists(t => t.Client == c.Id && t.Steady)) >= Needed(tryers);
    }

    // Whether it's this computer's turn.
    private bool Its(Client c, RolloutFile f, Dictionary<string, Client> all, HashSet<string> gone)
    {
        if (f.RestAt is not { } rest)
        {
            var tryers = Tryers(f, all);
            // One that doesn't return, or is switched off before it has proved anything, makes room for another.
            var trying = tryers.Count(x => f.Takes.Exists(t => t.Client == x.Id && (t.Steady || (!gone.Contains(t.Client) && Now - (t.On ?? t.Offered) < 2 * SteadyAfter + Late))));
            // But never more than twice as many: a client that checks in once and then dies must not work its way through everyone.
            return tryers.Exists(x => x.Id == c.Id) && trying < Needed(tryers) && f.Takes.Count(t => !t.Steady) < 2 * Needed(tryers);
        }
        var stage = Stage(c);
        if (Now < (stage == 0 ? rest : rest + Rest))
        {
            return false;
        }
        // Domain controllers one at a time, each only after the one before it works.
        return stage == 2 ? !f.Takes.Exists(t => !t.Steady && all.TryGetValue(t.Client, out var other) && Stage(other) == 2)
            : f.Takes.Count(t => !t.Steady && !gone.Contains(t.Client)) < Math.Max(10, all.Count / 10);
    }

    /// <summary>older than the client this server has</summary>
    public static bool IsBehind(string? version) =>
        Version.TryParse(version, out var theirs) && Version.TryParse(Product.ClientVersion, out var ours) && theirs < ours;

    private static int Stage(Client c) => DeviceGroups.Auto(c) switch { DeviceGroups.Controllers => 2, DeviceGroups.Servers => 1, _ => 0 };

    // Offered the new client a while ago and not seen with it since, or seen once and then not for days. Time this server itself was off doesn't count.
    private HashSet<string> MissingIds(RolloutFile f, Dictionary<string, Client> all) =>
        [.. f.Takes.Where(t => !t.Steady && !t.Back && all.ContainsKey(t.Client) && Now - Max(t.On ?? t.Offered, started) >= (t.On is null ? Late : Around)).Select(t => t.Client)];

    private static DateTime Max(DateTime a, DateTime b) => a > b ? a : b;

    // A few computers are always switched off at the wrong moment, so one missing is not enough.
    private static int MostMissing(RolloutFile f, int computers) => f.RestAt is null ? 2 : 3 + computers / 50;
}
