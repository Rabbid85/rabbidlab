using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RabbidLab.Server;

/// <summary>A link: address, what it is, the machine it is on, and its icon (a data: URL, so CSP allows it).</summary>
public sealed class Link
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Url { get; set; } = "";
    public string? Description { get; set; }

    /// <summary>The IP address or host name to show, such as 192.168.2.23.</summary>
    public string? Address { get; set; }

    /// <summary>The heading it sits under, such as Network or Media; null for none.</summary>
    public string? Group { get; set; }
    public string? Icon { get; set; }

    /// <summary>Where the icon came from: a path on the site (or DuckDuckGo), or "own" if uploaded. Null for links saved before this was tracked.</summary>
    public string? IconFrom { get; set; }

    /// <summary>Where it sits in its group once it has been dragged there; links nobody has placed follow, by name.</summary>
    public int? Place { get; set; }
    public DateTime Added { get; set; }
    public string? AddedBy { get; set; }

    /// <summary>The sensor watching it, by id: its dot comes from that sensor, which alerts when it's down.</summary>
    public string? Sensor { get; set; }

    /// <summary>A link to a Developer tools test address: up or down, played rather than checked, and gone at Expires.</summary>
    public string? Test { get; set; }
    public DateTime? Expires { get; set; }

    /// <summary>The roles whose people see it, by id; null for everyone. People who manage links see them all.</summary>
    public List<string>? Roles { get; set; }

    /// <summary>The person it belongs to (UserKeys.PersonOf): only they see it. Null for a link for everyone or for roles.</summary>
    public string? Owner { get; set; }

    /// <summary>The admin portal it came from in the catalogue (Links tab Admin portals), by key; null for one typed in.</summary>
    public string? Catalog { get; set; }

    /// <summary>A copy to change: the links in the list are being read by other requests.</summary>
    public Link Copy()
    {
        var c = (Link)MemberwiseClone();
        c.Roles = Roles is null ? null : [.. Roles];
        return c;
    }
}

public sealed class LinksFile
{
    public List<Link> Links { get; set; } = [];

    /// <summary>The groups in the order the page shows them. One can be empty.</summary>
    public List<string> Groups { get; set; } = [];

    /// <summary>Seconds between checks of each link.</summary>
    public int CheckEvery { get; set; } = 60;

    /// <summary>Seconds a link goes unanswered before it shows as down; 0 is the first failed check.</summary>
    public int DownAfter { get; set; } = 30;

    /// <summary>Whether Fill in writes a description for a product it recognises, such as TrueNAS or iDRAC (KnownSites).</summary>
    public bool Describe { get; set; } = true;

    /// <summary>Whether the links already here have been given those descriptions since Describe was last turned on.</summary>
    public bool Described { get; set; }

    /// <summary>The links each person hid from their own Links page, by person (UserKeys.PersonOf), then link id.</summary>
    public Dictionary<string, List<string>> Hidden { get; set; } = [];
}

/// <summary>What a site says about itself, for filling in a new link.</summary>
public sealed record LinkLook(string? Name, string? Description, string? Address, string? Icon, string? Problem, string? IconFrom = null, bool Served = false);

/// <summary>Whether the link's site answered its last check (At). Down only after it has failed since Since for the configured time. Week is the share of the last 7 days it answered, for a watched link; Cert is its site's certificate as last seen; Alert names the alert type its sensor uses, empty while it sends none.</summary>
public sealed record LinkState(bool Up, bool Down, int? Ms, int? Code, DateTime? Since, DateTime? At, string? Why = null, double? Week = null, LinkCert? Cert = null, string? Alert = null);

/// <summary>A site's certificate: days until it runs out (below 0 once it has), whether it signed itself, and who issued it.</summary>
public sealed record LinkCert(int Days, bool Self, string? By = null);

/// <summary>The certificates sites showed the link checks and the sensors, by host, read from the handshake those checks make anyway. Kept for the cards' Certificate figure.</summary>
public static class SiteCerts
{
    private const int Most = 2048; // hosts kept; a lab has tens
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (DateTime Ends, bool Self, string By)> Seen = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>For SslOptions: notes the certificate, then accepts it, as the checks accept any (homelab gear signs its own).</summary>
    public static bool Note(object sender, System.Security.Cryptography.X509Certificates.X509Certificate? cert, System.Security.Cryptography.X509Certificates.X509Chain? chain, System.Net.Security.SslPolicyErrors errors)
    {
        if (sender is System.Net.Security.SslStream { TargetHostName: { Length: > 0 } host } && cert is System.Security.Cryptography.X509Certificates.X509Certificate2 c)
        {
            Keep(host, c);
        }
        return true;
    }

    /// <summary>Keeps what a certificate sensor read from a port.</summary>
    public static void Keep(string host, int port, System.Security.Cryptography.X509Certificates.X509Certificate2 c) => Keep($"{host}:{port}", c);

    private static void Keep(string key, System.Security.Cryptography.X509Certificates.X509Certificate2 c)
    {
        if (Seen.Count < Most || Seen.ContainsKey(key))
        {
            Seen[key] = (c.NotAfter.ToUniversalTime(), c.SubjectName.RawData.AsSpan().SequenceEqual(c.IssuerName.RawData), c.GetNameInfo(System.Security.Cryptography.X509Certificates.X509NameType.SimpleName, true));
        }
    }

    /// <summary>The certificate of an https address's host, as last seen; null for http or a host not seen yet.</summary>
    public static LinkCert? Of(string url, DateTime now) => Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps ? Find(u.Host, now) : null;

    /// <summary>The certificate a certificate sensor last read from a port.</summary>
    public static LinkCert? Of(string host, int port, DateTime now) => Find($"{host}:{port}", now);

    private static LinkCert? Find(string key, DateTime now) => Seen.TryGetValue(key, out var c) ? new((int) Math.Floor((c.Ends - now).TotalDays), c.Self, c.By) : null;
}

/// <summary>When each person opened each link from Links, kept a week (and always their last), for the cards' Last opened and Opened this week.</summary>
public sealed class LinkOpensFile
{
    /// <summary>By person (UserKeys.PersonOf), then link id: the times it was opened.</summary>
    public Dictionary<string, Dictionary<string, List<DateTime>>> People { get; set; } = [];
}

/// <summary>Each person's own opens of the links (link-opens.json), apart from links.json so an open never makes open pages read the links again.</summary>
public sealed class LinkOpens(DataFolder folder, TimeProvider clock)
{
    private const int MostPerLink = 100; // a week of opens kept, per link and person
    private static readonly TimeSpan Week = TimeSpan.FromDays(7);
    private readonly JsonFile<LinkOpensFile> file = folder.Json<LinkOpensFile>("link-opens.json", new(JsonSerializerDefaults.Web));

    /// <summary>Notes that this person opened the link now; returns what their card says of it.</summary>
    public object Opened(string person, string id)
    {
        lock (file.Gate)
        {
            var f = file.Read();
            var now = clock.GetUtcNow().UtcDateTime;
            var mine = f.People.TryGetValue(person, out var had) ? new Dictionary<string, List<DateTime>>(had) : [];
            var times = mine.TryGetValue(id, out var before) ? before.Where(t => now - t < Week).ToList() : [];
            times.Add(now);
            mine[id] = times.Count > MostPerLink ? times[^MostPerLink..] : times;
            f.People = new(f.People) { [person] = mine };
            file.Save(f);
            return Said(mine[id], now);
        }
    }

    /// <summary>This person's opens, by link id: when last, and how many in the last 7 days.</summary>
    public Dictionary<string, object> Of(string person)
    {
        lock (file.Gate)
        {
            var now = clock.GetUtcNow().UtcDateTime;
            return file.Read().People.TryGetValue(person, out var mine) ? mine.Where(p => p.Value.Count > 0).ToDictionary(p => p.Key, p => Said(p.Value, now)) : [];
        }
    }

    // A week's opens are kept, and always the last, however long ago.
    private static object Said(List<DateTime> times, DateTime now) => new { last = times[^1], week = times.Count(t => now - t < Week) };

    /// <summary>Forgets a link that was deleted, for everyone.</summary>
    public void Forget(string id)
    {
        lock (file.Gate)
        {
            var f = file.Read();
            if (!f.People.Values.Any(m => m.ContainsKey(id)))
            {
                return;
            }
            f.People = f.People.ToDictionary(p => p.Key, p => p.Value.Where(l => l.Key != id).ToDictionary(l => l.Key, l => l.Value));
            file.Save(f);
        }
    }
}

/// <summary>How one person lays out Links: the view, and the size of each link on the board (w wide, b big; small isn't kept).</summary>
public sealed class LinkLayout
{
    public string? View { get; set; }
    public Dictionary<string, string> Sizes { get; set; } = [];
}

public sealed class LinkLayoutsFile
{
    /// <summary>By person (UserKeys.PersonOf).</summary>
    public Dictionary<string, LinkLayout> People { get; set; } = [];
}

/// <summary>A change to your own layout: the view, or one link's size on the board.</summary>
public sealed record LinkLayoutForm(string? View, string? Id, string? Size);

/// <summary>Each person's Links view and board sizes (link-looks.json), so they follow them to any browser. Apart from links.json, so a change never makes open pages read the links again.</summary>
public sealed class LinkLayouts(DataFolder folder)
{
    public const string Start = "panels";
    public static readonly IReadOnlySet<string> Views = new HashSet<string> { "panels", "plain", "logos", "pictures", "board", "folders", "list" };
    private static readonly IReadOnlySet<string> Sizes = new HashSet<string> { "s", "w", "b" };
    private readonly JsonFile<LinkLayoutsFile> file = folder.Json<LinkLayoutsFile>("link-layouts.json", new(JsonSerializerDefaults.Web));

    /// <summary>This person's view and sizes; the panels and every link small until they change them.</summary>
    public object Of(string person)
    {
        lock (file.Gate)
        {
            return Said(file.Read().People.GetValueOrDefault(person));
        }
    }

    /// <summary>Sets the view, or one link's size. A size is only for a link this person sees (known).</summary>
    public object Set(string person, LinkLayoutForm form, Func<string, bool> known)
    {
        if (form.View is { } view && !Views.Contains(view))
        {
            throw new ToolProblem("That is not a view Links has.");
        }
        if (form.Id is { } id && (form.Size is not { } size || !Sizes.Contains(size) || !known(id)))
        {
            throw new ToolProblem("Link not found, or not a size a link can be.");
        }
        lock (file.Gate)
        {
            var f = file.Read();
            var had = f.People.GetValueOrDefault(person);
            var look = new LinkLayout { View = form.View ?? had?.View, Sizes = new(had?.Sizes ?? []) };
            if (form.Id is { } link)
            {
                look.Sizes.Remove(link);
                if (form.Size != "s")
                {
                    look.Sizes[link] = form.Size!;
                }
            }
            look.Sizes = look.Sizes.Where(p => known(p.Key)).ToDictionary(p => p.Key, p => p.Value); // links since deleted go
            f.People = new(f.People) { [person] = look };
            file.Save(f);
            return Said(look);
        }
    }

    /// <summary>Forgets a link that was deleted, for everyone.</summary>
    public void Forget(string id)
    {
        lock (file.Gate)
        {
            var f = file.Read();
            if (!f.People.Values.Any(p => p.Sizes.ContainsKey(id)))
            {
                return;
            }
            f.People = f.People.ToDictionary(p => p.Key, p => new LinkLayout { View = p.Value.View, Sizes = p.Value.Sizes.Where(s => s.Key != id).ToDictionary(s => s.Key, s => s.Value) });
            file.Save(f);
        }
    }

    private static object Said(LinkLayout? look) => new { view = look?.View is { } v && Views.Contains(v) ? v : Start, sizes = look?.Sizes ?? [] };
}

/// <summary>What the page gets: each link's state, seconds until the next poll, Revision, which bumps whenever the links change, and when the last check ran, how long it took (ms) and when the next is due.</summary>
public sealed record LinkStates(Dictionary<string, LinkState> States, int Next, int Revision, DateTime? Checked = null, int Took = 0, DateTime? Due = null);

/// <summary>The Links page's links (links.json). A lookup reads the site's title, description and icon like a browser, and its IP from DNS. Homelab sites are mostly self-signed, so these reads accept any cert: they only read what the page shows anyone.</summary>
public sealed class Links(DataFolder folder, TimeProvider clock)
{
    private const int MaxPage = 512 * 1024;
    private const int MaxIcon = 192 * 1024;
    private const int MaxIconFile = 512 * 1024; // read this far, so a big .ico can be cut down to one picture
    private static readonly Regex IconLinkTag = new(@"<link\b[^>]*\brel\s*=\s*[""']?[^""'>]*icon", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(250)); // a page's head lists an icon
    private const string NoIcon = "none"; // a link shown with no icon at all; with none saved it shows its first letter
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private const int ChecksAtOnce = 16;
    public const int MostOwn = 100; // links only one person sees, each
    private static readonly TimeSpan LookFor = TimeSpan.FromSeconds(12); // a lookup in all: the page, its icon, every byte
    private static readonly TimeSpan CheckFor = TimeSpan.FromSeconds(10); // one check of one link: an iDRAC can take 4 seconds to answer (set before the clients below)
    private static readonly HttpClient Http = MakeHttp(guarded: false); // whether the links answer
    private static readonly HttpClient Reader = MakeHttp(guarded: true); // reading a site someone typed
    private readonly JsonFile<LinksFile> file = folder.Json<LinksFile>("links.json", Json);
    private static readonly int[] EveryChoices = [15, 30, 60, 300];
    private static readonly int[] DownChoices = [0, 15, 30, 60, 300];
    private readonly Dictionary<string, Checked> seen = []; // each link's last check, by id
    private Task? check; // the check under way, or the last one
    private DateTime? lastRound; // when the last check finished, and how long it took
    private int lastTook;
    private Task? describing; // the links here being given descriptions of known products, or the last time they were
    private int revision; // goes up with every change to the links, so open pages read them again

    private sealed record Checked(string Url, bool Up, int? Ms, int? Code, DateTime At, DateTime? Since, string? Why = null);

    private Lock gate => file.Gate;

    // Every change is saved through here, under the lock.
    private void Store(LinksFile f)
    {
        file.Save(f);
        revision++;
    }

    public IReadOnlyList<Link> All()
    {
        lock (gate)
        {
            Sweep();
            return [.. file.Read().Links];
        }
    }

    private static List<string> Known(LinksFile f) => Grouping.Known(f.Groups, f.Links.Select(l => l.Group));

    // Test links past their time go. Called under the lock.
    private void Sweep()
    {
        var f = file.Read();
        var now = clock.GetUtcNow().UtcDateTime;
        if (f.Links.RemoveAll(l => l.Expires is { } end && end <= now) == 0)
        {
            return;
        }
        Store(f);
    }

    // A copy with another description: the links in the list are being read by other requests.
    private static Link WithDescription(Link l, string? description)
    {
        var c = l.Copy();
        c.Description = description;
        return c;
    }

    /// <summary>True if this person sees the link: their own, one for everyone, one for a role they have, or any if they manage links.</summary>
    public static bool Sees(Link l, string person, IReadOnlySet<string> roles, bool manages) =>
        l.Owner is { } owner ? owner == person : l.Roles is not { Count: > 0 } || manages || l.Roles.Any(roles.Contains);

    /// <summary>The links this person hid from their own page.</summary>
    public IReadOnlyList<string> HiddenOf(string person)
    {
        lock (gate)
        {
            return file.Read().Hidden.TryGetValue(person, out var ids) ? [.. ids] : [];
        }
    }

    /// <summary>Hides a link from this person's page, or shows it again. False when the link isn't there.</summary>
    public bool Hide(string person, string id, bool hidden)
    {
        lock (gate)
        {
            var f = file.Read();
            if (!f.Links.Any(l => l.Id == id))
            {
                return false;
            }
            var ids = f.Hidden.TryGetValue(person, out var had) ? [.. had] : new List<string>();
            ids.Remove(id);
            if (hidden)
            {
                ids.Add(id);
            }
            f.Hidden = new(f.Hidden) { [person] = ids };
            if (ids.Count == 0)
            {
                f.Hidden.Remove(person);
            }
            Store(f);
            return true;
        }
    }

    public int Revision
    {
        get
        {
            lock (gate)
            {
                return revision;
            }
        }
    }

    /// <summary>Whether Fill in describes products it recognises.</summary>
    public bool Describes()
    {
        lock (gate)
        {
            return file.Read().Describe;
        }
    }

    /// <summary>Turns describing known products on or off. Off takes the descriptions it wrote off the links; typed ones stay.</summary>
    public void SetDescribe(bool on)
    {
        lock (gate)
        {
            var f = file.Read();
            if (f.Describe == on)
            {
                return;
            }
            f.Describe = on;
            f.Described = false;
            if (!on)
            {
                for (var i = 0; i < f.Links.Count; i++)
                {
                    if (KnownSites.IsOurs(f.Links[i].Description))
                    {
                        f.Links[i] = WithDescription(f.Links[i], null);
                    }
                }
            }
            Store(f);
        }
    }

    /// <summary>Gives undescribed links of known products a description, once each time describing is turned on. Returns the running pass or a new one.</summary>
    public Task Describing()
    {
        lock (gate)
        {
            var f = file.Read();
            if (f.Describe && !f.Described && (describing is null || describing.IsCompleted))
            {
                describing = Task.Run(DescribeAll);
            }
            return describing ?? Task.CompletedTask;
        }
    }

    // A link with no description, or only the site's own tagline (which Fill in copied), gets the known one. A typed description stays.
    private async Task DescribeAll()
    {
        List<Link> links;
        lock (gate)
        {
            links = [.. file.Read().Links.Where(l => l.Description is null || IsWeb(l.Url))];
        }
        using var room = new SemaphoreSlim(ChecksAtOnce);
        var found = await Task.WhenAll(links.Select(async l =>
        {
            // The name or host name is usually enough; otherwise the page is read, as Fill in does.
            var named = KnownSites.Describe(l.Name, l.Url);
            if ((named is not null && l.Description is null) || !IsWeb(l.Url))
            {
                return (l.Id, l.Url, Was: l.Description, Text: named);
            }
            await room.WaitAsync();
            try
            {
                using var cut = new CancellationTokenSource(LookFor);
                var (html, _, _) = await Page(Http, new Uri(l.Url), cut.Token);
                var lan = await Ip(new Uri(l.Url).Host, cut.Token) is { } ip && OnLan(ip); // an internet site's page names all sorts of products
                var text = named ?? KnownSites.Describe(l.Name, l.Url, lan ? html : null);
                return (l.Id, l.Url, Was: l.Description, Text: l.Description is null || FromSite(l.Description, Meta(html, "description")) ? text : null);
            }
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException or UriFormatException or InvalidOperationException or NotSupportedException)
            {
                return (l.Id, l.Url, Was: l.Description, Text: l.Description is null ? named : null);
            }
            finally
            {
                room.Release();
            }
        }));
        lock (gate)
        {
            var f = file.Read();
            if (!f.Describe)
            {
                return; // turned off while the pages were read
            }
            var changed = false;
            foreach (var (id, url, was, text) in found)
            {
                var at = f.Links.FindIndex(l => l.Id == id);
                // Not one changed in the meantime.
                if (text is not null && at >= 0 && f.Links[at].Description == was && f.Links[at].Url == url)
                {
                    f.Links[at] = WithDescription(f.Links[at], text);
                    changed = true;
                }
            }
            f.Described = true;
            file.Save(f);
            if (changed)
            {
                revision++;
            }
        }
    }

    private static bool IsWeb(string url) =>
        url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase);

    // The site's own description, maybe cut to the 200 characters a description can have.
    private static bool FromSite(string description, string? meta) =>
        meta is not null && (description == meta || (description.Length >= 100 && meta.StartsWith(description, StringComparison.Ordinal)));

    public IReadOnlyList<string> Groups()
    {
        lock (gate)
        {
            Sweep();
            return Known(file.Read());
        }
    }

    /// <summary>A new, empty group; the answer is why it can't be made.</summary>
    public string? AddGroup(string? name)
    {
        lock (gate)
        {
            var f = file.Read();
            var known = Known(f);
            if (Grouping.Add(known, name) is { } problem)
            {
                return problem;
            }
            f.Groups = known;
            Store(f);
            return null;
        }
    }

    /// <summary>Renames a group and takes its links with it; the answer is why it can't be.</summary>
    public string? RenameGroup(string? name, string? to)
    {
        lock (gate)
        {
            var f = file.Read();
            var known = Known(f);
            if (Grouping.Rename(known, name, to, out var old) is { } problem)
            {
                return problem;
            }
            f.Groups = known;
            Regroup(f, old, Grouping.Clean(to));
            Store(f);
            return null;
        }
    }

    /// <summary>Deletes a group; its links stay, ungrouped. Returns how many links, or null if the group doesn't exist.</summary>
    public int? DeleteGroup(string? name)
    {
        lock (gate)
        {
            var f = file.Read();
            var known = Known(f);
            if (!Grouping.Remove(known, name, out var old))
            {
                return null;
            }
            f.Groups = known;
            var moved = Regroup(f, old, null);
            Store(f);
            return moved;
        }
    }

    /// <summary>Puts the groups in this order. A group left out keeps its place after the ones named.</summary>
    public void OrderGroups(IReadOnlyList<string>? names)
    {
        lock (gate)
        {
            var f = file.Read();
            f.Groups = Grouping.Order(Known(f), names);
            Store(f);
        }
    }

    // A new object for each link that moves: the ones in the list are being read by other requests.
    private static int Regroup(LinksFile f, string from, string? to)
    {
        var moved = 0;
        for (var i = 0; i < f.Links.Count; i++)
        {
            var l = f.Links[i];
            if (Grouping.Same.Equals(l.Group, from))
            {
                var c = l.Copy();
                c.Group = to;
                f.Links[i] = c;
                moved++;
            }
        }
        return moved;
    }

    /// <summary>Saves a link (new if id is null) or returns why not. testing: Developer tools are on, so a test address makes a test link. owner: who it belongs to for a private link (form.Who "me"). Roles come from form.Roles when form.Who is "roles", already validated by the caller.</summary>
    public (Link? Link, string? Problem) Save(string? id, LinkForm form, string by, bool testing = false, string? owner = null)
    {
        var roles = form.Who == "roles" ? (form.Roles ?? []).Where(r => !string.IsNullOrWhiteSpace(r)).Select(r => r.Trim()).Distinct().ToList() : null;
        if (roles is { Count: 0 })
        {
            return (null, "Select at least one role that sees the link.");
        }
        if ((form.Catalog?.Length ?? 0) > 120)
        {
            return (null, "That is not a portal in the catalogue.");
        }
        if (Clean(form.Url) is not { } url)
        {
            return (null, "Enter a valid URL. Links start with http://, https:// or another scheme, such as ssh://.");
        }
        var name = Blank(form.Name) ?? new Uri(url).Host;
        if (name.Length > 60 || (form.Description?.Length ?? 0) > 200 || (form.Group?.Length ?? 0) > 40 || (form.Address?.Length ?? 0) > 100)
        {
            return (null, "Too long. Names can be up to 60 characters, groups 40 and descriptions 200.");
        }
        if (form.Icon is { Length: > 0 } icon && icon != NoIcon && (!icon.StartsWith("data:image/", StringComparison.Ordinal) || icon.Length > MaxIcon * 4 / 3 + 64))
        {
            return (null, "The icon must be an image of 192 KB or less.");
        }
        lock (gate)
        {
            var f = file.Read();
            var at = id is null ? -1 : f.Links.FindIndex(l => l.Id == id);
            if (id is not null && at < 0)
            {
                return (null, "Link not found. It may have been deleted.");
            }
            if (at < 0 && f.Links.Count >= 500)
            {
                return (null, $"{Product.Title} supports up to 500 links.");
            }
            var old = at < 0 ? null : f.Links[at];
            if (owner is not null && old?.Owner != owner && f.Links.Count(l => l.Owner == owner) >= MostOwn)
            {
                return (null, $"You can have up to {MostOwn} links only you see.");
            }
            // A group typed for the first time is made, at the end. One that's there keeps its own spelling.
            var known = Known(f);
            var (group, full) = Grouping.Join(known, form.Group);
            if (full is not null)
            {
                return (null, full);
            }
            f.Groups = known;
            // A new object each time: the ones in the list are being read by other requests.
            var link = new Link
            {
                Id = old?.Id ?? Convert.ToHexString(RandomNumberGenerator.GetBytes(6)).ToLowerInvariant(),
                Added = old?.Added ?? clock.GetUtcNow().UtcDateTime,
                AddedBy = old is null ? by : old.AddedBy,
                Name = name,
                Url = url,
                Description = Blank(form.Description),
                Address = Blank(form.Address),
                Group = group,
                Icon = Blank(form.Icon),
                // The same icon keeps where it came from; a new one says, or is someone's own when it doesn't.
                IconFrom = Blank(form.Icon) is not { } kept ? null : kept == old?.Icon ? old.IconFrom : Blank(form.IconFrom) ?? "own",
                Place = form.Place ?? old?.Place,
                Sensor = owner is null ? old?.Sensor : null,
                Roles = owner is null ? roles : null,
                Owner = owner,
                Catalog = Blank(form.Catalog) ?? (old?.Url == url ? old.Catalog : null),
            };
            if (testing && DevTools.IsTest(url))
            {
                link.Test = DevTools.IsDown(url) ? "down" : "up";
                link.Expires = clock.GetUtcNow().UtcDateTime + DevTools.Lasts;
            }
            if (at < 0)
            {
                f.Links.Add(link);
            }
            else
            {
                f.Links[at] = link;
            }
            Store(f);
            return (link, null);
        }
    }

    /// <summary>The link watched by a sensor (by id), or by none. The link as it is now, or null when it isn't there.</summary>
    public Link? SetSensor(string id, string? sensor)
    {
        lock (gate)
        {
            var f = file.Read();
            var at = f.Links.FindIndex(l => l.Id == id);
            if (at < 0)
            {
                return null;
            }
            // A copy: the ones in the list are being read by other requests.
            var link = JsonSerializer.Deserialize<Link>(JsonSerializer.Serialize(f.Links[at], Json), Json)!;
            link.Sensor = sensor;
            f.Links[at] = link;
            Store(f);
            return link;
        }
    }

    public Link? Delete(string id)
    {
        lock (gate)
        {
            var f = file.Read();
            var link = f.Links.FirstOrDefault(l => l.Id == id);
            if (link is not null)
            {
                f.Links.Remove(link);
                f.Hidden = f.Hidden.Select(p => (p.Key, Ids: p.Value.Where(x => x != id).ToList())).Where(p => p.Ids.Count > 0).ToDictionary(p => p.Key, p => p.Ids);
                Store(f);
                seen.Remove(id);
            }
            return link;
        }
    }

    /// <summary>Everything Links stores as one export: links and groups in order, and the check intervals. Private links are left out.</summary>
    public LinksExport Export()
    {
        lock (gate)
        {
            var f = file.Read();
            return new LinksExport(LinksExport.Is, 1, clock.GetUtcNow().UtcDateTime, new LinkChecksForm(Every(f), After(f)), Known(f),
                [.. f.Links.Where(l => l.Owner is null).Select(l => new LinkForm(l.Name, l.Url, l.Description, l.Address, l.Group, l.Icon, l.Place,
                    Who: l.Roles is { Count: > 0 } ? "roles" : null, Roles: l.Roles, Catalog: l.Catalog))]);
        }
    }

    /// <summary>Imports an export alongside what is here: groups and link addresses not already present, and the check intervals. Null if the file isn't a Links export.</summary>
    public LinksImported? Import(LinksExport data, string by)
    {
        if (data.Kind != LinksExport.Is || (data.Links is null && data.Groups is null))
        {
            return null;
        }
        var groups = Groups().Count;
        foreach (var g in data.Groups ?? [])
        {
            AddGroup(g); // one that's here already stays as it is
        }
        var have = All().Select(l => l.Url).ToHashSet(StringComparer.OrdinalIgnoreCase);
        int added = 0, skipped = 0, refused = 0;
        foreach (var l in data.Links ?? [])
        {
            if (Clean(l.Url) is { } url && !have.Add(url))
            {
                skipped++;
            }
            else if (Save(null, l, by).Link is null)
            {
                refused++;
            }
            else
            {
                added++;
            }
        }
        var checks = data.Checks is { } c && SetChecks(c.Every, c.DownAfter) is null;
        return new LinksImported(added, Groups().Count - groups, skipped, refused, checks);
    }

    /// <summary>Re-reads a link's site, as Fill in does: a site-sourced icon is updated, a missing or auto-written description is filled, and its IP if on the lab's network. An uploaded icon, No icon, a typed description and the name stay. Null if the link is gone.</summary>
    public async Task<LinkRefreshed?> Refresh(string id, CancellationToken stop, bool guarded = true)
    {
        Link? was;
        bool describe;
        lock (gate)
        {
            var f = file.Read();
            was = f.Links.FirstOrDefault(l => l.Id == id);
            describe = f.Describe;
        }
        if (was is null)
        {
            return null;
        }
        if (was.Test is not null)
        {
            return new LinkRefreshed(was, [], null);
        }
        // An icon of unknown origin (saved before origin was tracked, or the site didn't answer last time) is compared with what the site serves.
        var unsure = was.Icon is { } saved && saved != NoIcon && was.IconFrom is null or "kept" ? saved : null;
        var look = await Look(was.Url, stop, guarded, describe, served: unsure);
        lock (gate)
        {
            var f = file.Read();
            var at = f.Links.FindIndex(l => l.Id == id);
            if (at < 0)
            {
                return null;
            }
            var now = f.Links[at];
            List<string> changed = [];
            var icon = now.Icon;
            var from = now.IconFrom;
            if (now.Icon is null && look.Icon is { } found)
            {
                icon = found;
                from = look.IconFrom;
                changed.Add("icon");
            }
            else if (now.Icon != NoIcon && now.IconFrom is { } site && site is not ("own" or "kept"))
            {
                // One from the site is brought up to date with what the site serves now.
                if (look.Problem is null && look.Icon is { } current && current != now.Icon)
                {
                    icon = current;
                    from = look.IconFrom;
                    changed.Add("icon");
                }
            }
            else if (unsure is not null && now.Icon == unsure)
            {
                // If the saved icon is one of the site's own, switch to the one its browser tab shows. Any other icon is someone's upload and stays. A site that doesn't answer keeps what it has ("kept") until the next refresh.
                if (look.Problem is null && look.Served && look.Icon is { } tab && tab != now.Icon)
                {
                    icon = tab;
                    changed.Add("icon");
                }
                from = look.Problem is not null ? "kept" : look.Served ? look.IconFrom : "own";
            }
            var description = now.Description;
            if (now.Description is null || KnownSites.IsOurs(now.Description))
            {
                // Known-product description first, as the dialog does; an old one of ours that no longer fits is dropped once the site has answered.
                var text = (describe ? KnownSites.Describe(now.Name, now.Url) : null) ?? Blank(look.Description);
                var next = text is not null ? (text.Length > 200 ? text[..200] : text) : look.Problem is null ? null : now.Description;
                if (next != now.Description)
                {
                    description = next;
                    changed.Add("description");
                }
            }
            var address = now.Address;
            if (now.Address is null && Blank(look.Address) is { } ip && OnLan(ip))
            {
                address = ip;
                changed.Add("IP");
            }
            // Skip if the link was edited while its site was being read, or if nothing changed (including the icon's origin).
            if ((changed.Count == 0 && from == now.IconFrom) || now.Url != was.Url)
            {
                return new LinkRefreshed(now, [], changed.Count == 0 ? look.Problem : null);
            }
            var link = now.Copy();
            (link.Icon, link.IconFrom, link.Description, link.Address) = (icon, from, description, address);
            f.Links[at] = link;
            Store(f);
            return new LinkRefreshed(link, changed, null);
        }
    }

    /// <summary>Reads a site's name, description, IP and icon. guarded (always, except in tests): not this server or a link-local address. describe: a recognised product gets its description from KnownSites.</summary>
    public static async Task<LinkLook> Look(string? address, CancellationToken stop, bool guarded = true, bool describe = false, string? served = null)
    {
        if (Clean(address) is not { } url)
        {
            return new LinkLook(null, null, null, null, "Enter a valid URL.");
        }
        var uri = new Uri(url);
        using var cut = CancellationTokenSource.CreateLinkedTokenSource(stop);
        cut.CancelAfter(LookFor);
        var ip = await Ip(uri.Host, cut.Token);
        var lan = ip is not null && (OnLan(ip) || (IPAddress.TryParse(ip, out var self) && IPAddress.IsLoopback(self))); // the lab, or this computer
        if (uri.Scheme is not ("http" or "https"))
        {
            return new LinkLook(uri.Host, describe ? KnownSites.Describe(uri.Host, url) : null, ip, null, null);
        }
        try
        {
            var http = guarded ? Reader : Http;
            var (html, where, ok) = await Page(http, uri, cut.Token);
            // Redirected to another site (an external sign-in page, say): that page's name and icon aren't this site's. The site's own icon is still tried at the usual paths.
            if (!SameSite(uri.Host, where.Host) && await Ip(where.Host, cut.Token) != ip)
            {
                (html, where, ok) = ("", uri, false);
            }
            var name = ok ? Named(html) : null; // an error page's title ("Not Found") is no name
            var about = ok ? Meta(html, "description") : null;
            var (icon, from, saw) = await Icon(http, html, where, cut.Token, same: served);
            var pages = html;
            // A front page with no title or icon is a gateway to the real one (vCenter): read the page behind its first link.
            if (name is null && icon is null && FirstLink(html, where) is { } onward)
            {
                (html, where, ok) = await Page(http, onward, cut.Token);
                name = ok ? Named(html) : null;
                about ??= ok ? Meta(html, "description") : null;
                pages += html;
                (icon, from, saw) = await Icon(http, html, where, cut.Token, same: served);
            }
            // A public site behind a bot check still has an icon at DuckDuckGo. Never asked for a host on the lab's network.
            if (icon is null && ip is not null && Public(ip) && Uri.CheckHostName(uri.Host) == UriHostNameType.Dns)
            {
                (icon, from, _) = await Icon(http, "", new Uri($"https://icons.duckduckgo.com/ip3/{uri.Host}.ico"), cut.Token, only: true);
                saw |= served is not null && icon == served;
            }
            // A page whose title is set by script (ESXi, iDRAC, TrueNAS) uses the machine's DNS name, on the lab's network only.
            name ??= lan ? await Machine(ip, cut.Token) : null;
            // A known product's own description beats the site's, which is often marketing (vCenter's) or missing.
            return new LinkLook(name, (describe ? KnownSites.Describe(name, url, lan ? pages : null) : null) ?? about, ip, icon, null, from, saw);
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException)
        {
            var called = (lan ? await Machine(ip, stop) : null) ?? uri.Host;
            return new LinkLook(called, describe ? KnownSites.Describe(called, url) : null, ip, null, IsRefusal(e)
                ? $"{uri.Host} is on this server or a link-local address, which {Product.Title} does not read. Enter the details manually."
                : $"{uri.Host} did not respond. Enter the details manually.");
        }
    }

    /// <summary>True if a redirect landed on the same site: same name, a short or long form of it (nas and nas.amw.com), or another name under the same domain. IPs only match themselves.</summary>
    public static bool SameSite(string from, string to)
    {
        if (string.Equals(from, to, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        if (IPAddress.TryParse(from.Trim('[', ']'), out _) || IPAddress.TryParse(to.Trim('[', ']'), out _))
        {
            return false;
        }
        var (a, b) = (from.ToLowerInvariant().Split('.'), to.ToLowerInvariant().Split('.'));
        if (a.Length == 1 || b.Length == 1)
        {
            return a[0] == b[0];
        }
        // The last two labels are the domain, or three where the last two are a country's (example.co.uk).
        var keep = a[^1].Length == 2 && a[^2].Length <= 3 ? 3 : 2;
        return a.Length >= keep && b.Length >= keep && a[^keep..].SequenceEqual(b[^keep..]);
    }

    /// <summary>Whether a lookup must not read from this address: this server itself, or a link-local one.</summary>
    public static bool Refused(IPAddress address)
    {
        var ip = Addresses.Normal(address);
        return ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any) || ip.IsIPv6LinkLocal
            || (ip.AddressFamily == AddressFamily.InterNetwork && ip.GetAddressBytes() is [169, 254, ..]) || Addresses.OnServer(ip);
    }

    private static int Every(LinksFile f) => Math.Clamp(f.CheckEvery, EveryChoices[0], EveryChoices[^1]);

    private static int After(LinksFile f) => Math.Clamp(f.DownAfter, 0, DownChoices[^1]);

    // A link that didn't answer is asked again sooner than the others, until it answers or counts as down.
    private static int Retry(LinksFile f) => Math.Min(Every(f), Math.Clamp(After(f) / 3, 5, 30));

    /// <summary>How often each link is checked, and how long one goes unanswered before it shows as down, in seconds.</summary>
    public (int Every, int DownAfter) Checks()
    {
        lock (gate)
        {
            var f = file.Read();
            return (Every(f), After(f));
        }
    }

    /// <summary>Puts the links given in a group (null for none), in the order given; the answer is why it can't be.</summary>
    public string? Arrange(string? group, IReadOnlyList<string>? ids)
    {
        lock (gate)
        {
            var f = file.Read();
            var known = Known(f);
            var (name, problem) = Grouping.Join(known, group);
            if (problem is not null)
            {
                return problem;
            }
            f.Groups = known;
            var place = 0;
            foreach (var id in ids ?? [])
            {
                var at = f.Links.FindIndex(l => l.Id == id);
                if (at >= 0)
                {
                    var c = f.Links[at].Copy();
                    c.Group = name;
                    c.Place = place++;
                    f.Links[at] = c;
                }
            }
            Store(f);
            return null;
        }
    }

    /// <summary>Sets either or both; the answer is why it can't be.</summary>
    public string? SetChecks(int? every, int? downAfter)
    {
        if ((every is { } e && !EveryChoices.Contains(e)) || (downAfter is { } d && !DownChoices.Contains(d)) || (every is null && downAfter is null))
        {
            return "Select one of the listed times.";
        }
        lock (gate)
        {
            var f = file.Read();
            f.CheckEvery = every ?? Every(f);
            f.DownAfter = downAfter ?? After(f);
            Store(f);
            return null;
        }
    }

    /// <summary>Whether each http(s) link answers (any response counts: a sign-in page is up). Checked on request when the last check is older than the interval. A failed one is retried sooner, and shows down once a later check also failed, the configured time after the first.</summary>
    public async Task<LinkStates> States(CancellationToken stop, Func<string, bool>? watched = null)
    {
        _ = Describing(); // once after describing is turned on, in the background; the page reads the links again when it changes one
        Task running;
        lock (gate)
        {
            Sweep();
            // One check for everyone asking: the one under way, or a new one of the links that are due.
            if (check is null || check.IsCompleted)
            {
                var due = Due(file.Read(), clock.GetUtcNow().UtcDateTime, watched);
                check = due.Count > 0 ? Task.Run(() => Check(due)) : Task.CompletedTask;
            }
            running = check;
        }
        await running.WaitAsync(stop);
        lock (gate)
        {
            var f = file.Read();
            var now = clock.GetUtcNow().UtcDateTime;
            var after = TimeSpan.FromSeconds(After(f));
            var states = new Dictionary<string, LinkState>();
            foreach (var l in f.Links)
            {
                if (l.Test is { } test)
                {
                    states[l.Id] = test == "down" ? new LinkState(false, true, null, null, l.Added, now) : new LinkState(true, false, 12, 200, null, now);
                    continue;
                }
                if (seen.TryGetValue(l.Id, out var c) && c.Url == l.Url)
                {
                    states[l.Id] = new LinkState(c.Up, Confirmed(c, after), c.Ms, c.Code, c.Since, c.At, c.Why);
                }
            }
            var waiting = states.Values.Any(s => !s.Up && !s.Down);
            return new LinkStates(states, waiting ? Retry(f) : Math.Min(Every(f), 60), revision, lastRound, lastTook, NextDue(f, after, watched));
        }
    }

    /// <summary>Checks every link now (Check now on the page): one check for everyone asking, and none within 5 seconds of the last.</summary>
    public async Task<LinkStates> CheckNow(CancellationToken stop, Func<string, bool>? watched = null)
    {
        Task running;
        lock (gate)
        {
            if (check is null || check.IsCompleted)
            {
                var now = clock.GetUtcNow().UtcDateTime;
                var due = lastRound is { } last && now - last < TimeSpan.FromSeconds(5) ? [] : Due(file.Read(), now, watched, all: true);
                check = due.Count > 0 ? Task.Run(() => Check(due)) : Task.CompletedTask;
            }
            running = check;
        }
        await running.WaitAsync(stop);
        return await States(stop, watched);
    }

    // When the soonest link is due its next check: the interval after its last, sooner while it is being retried.
    private DateTime? NextDue(LinksFile f, TimeSpan after, Func<string, bool>? watched)
    {
        var every = TimeSpan.FromSeconds(Every(f));
        var retry = TimeSpan.FromSeconds(Retry(f));
        var next = (DateTime?) null;
        foreach (var l in f.Links)
        {
            if (!Checkable(f, l, watched) || !seen.TryGetValue(l.Id, out var c) || c.Url != l.Url)
            {
                continue;
            }
            var at = c.At + (!c.Up && !Confirmed(c, after) ? retry : every);
            if (next is null || at < next)
            {
                next = at;
            }
        }
        return next;
    }

    // Down = a check that failed that long after the first failure. Never the clock alone, so one missed check is never red.
    private static bool Confirmed(Checked c, TimeSpan after) => !c.Up && c.At - (c.Since ?? c.At) >= after;

    // Whether the server checks a link: http(s) only. One a sensor watches is left to the sensor; a private link isn't checked while its owner hides it.
    private static bool Checkable(LinksFile f, Link l, Func<string, bool>? watched) =>
        (l.Url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || l.Url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) && l.Test is null && !(l.Sensor is { } sensor && watched?.Invoke(sensor) == true)
        && !(l.Owner is { } owner && f.Hidden.TryGetValue(owner, out var hid) && hid.Contains(l.Id));

    // Links due a check, or every one with all.
    private List<Link> Due(LinksFile f, DateTime now, Func<string, bool>? watched = null, bool all = false)
    {
        var every = TimeSpan.FromSeconds(Every(f));
        var retry = TimeSpan.FromSeconds(Retry(f));
        var after = TimeSpan.FromSeconds(After(f));
        return [.. f.Links.Where(l =>
        {
            if (!Checkable(f, l, watched))
            {
                return false;
            }
            if (all || !seen.TryGetValue(l.Id, out var c) || c.Url != l.Url)
            {
                return true;
            }
            var waiting = !c.Up && !Confirmed(c, after);
            return now - c.At >= (waiting ? retry : every);
        })];
    }

    /// <summary>Why a check got no answer, in words for the page: what the down card and the square say.</summary>
    private static string Why(Exception e)
    {
        for (Exception? x = e; x is not null; x = x.InnerException)
        {
            switch (x)
            {
                case SocketException { SocketErrorCode: SocketError.ConnectionRefused }:
                    return "connection refused";
                case SocketException { SocketErrorCode: SocketError.HostNotFound or SocketError.NoData }:
                    return "host name not found in DNS";
                case SocketException { SocketErrorCode: SocketError.HostUnreachable or SocketError.NetworkUnreachable }:
                    return "host unreachable from this server";
                case System.Security.Authentication.AuthenticationException:
                    return "TLS handshake failed";
                case TimeoutException:
                    return "connection timed out after 8 seconds";
            }
        }
        return e is OperationCanceledException ? $"no response within {CheckFor.TotalSeconds:0} seconds" : "connection failed";
    }

    private async Task Check(List<Link> links)
    {
        var round = System.Diagnostics.Stopwatch.StartNew();
        using var room = new SemaphoreSlim(ChecksAtOnce);
        var answers = await Task.WhenAll(links.Select(async l =>
        {
            await room.WaitAsync();
            var timer = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                using var cut = new CancellationTokenSource(CheckFor);
                using var answer = await Http.GetAsync(l.Url, HttpCompletionOption.ResponseHeadersRead, cut.Token);
                return (Link: l, Up: true, Ms: (int?) timer.ElapsedMilliseconds, Code: (int?) answer.StatusCode, Why: (string?) null);
            }
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException or UriFormatException or InvalidOperationException or NotSupportedException)
            {
                return (Link: l, Up: false, Ms: (int?) null, Code: (int?) null, Why: (string?) Why(e));
            }
            finally
            {
                room.Release();
            }
        }));
        lock (gate)
        {
            var f = file.Read();
            var now = clock.GetUtcNow().UtcDateTime;
            // Unanswered checks only count as one stretch when nothing longer than this lies between them.
            var gap = TimeSpan.FromSeconds(Every(f) + 60);
            foreach (var a in answers)
            {
                var l = a.Link;
                var since = a.Up ? (DateTime?) null
                    : seen.TryGetValue(l.Id, out var old) && old.Url == l.Url && !old.Up && now - old.At <= gap ? old.Since : now;
                seen[l.Id] = new Checked(l.Url, a.Up, a.Ms, a.Code, now, since, a.Why);
            }
            lastRound = now;
            lastTook = (int) round.ElapsedMilliseconds;
            var kept = f.Links.Select(l => l.Id).ToHashSet();
            foreach (var id in seen.Keys.Where(id => !kept.Contains(id)).ToList())
            {
                seen.Remove(id);
            }
        }
    }

    // --- Reading a site ------------------------------------------------------------------------------------------

    /// <summary>A connection to an address a lookup doesn't read was asked for.</summary>
    private sealed class RefusedSite(string host) : IOException($"{host} is on this server or a link-local address");

    private static bool IsRefusal(Exception? e)
    {
        for (; e is not null; e = e.InnerException)
        {
            if (e is RefusedSite)
            {
                return true;
            }
        }
        return false;
    }

    private static HttpClient MakeHttp(bool guarded)
    {
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = true,
            MaxAutomaticRedirections = 5,
            AutomaticDecompression = DecompressionMethods.All, // an iDRAC only has its pages gzipped, and answers 404 to a reader that doesn't ask for that
            ConnectTimeout = TimeSpan.FromSeconds(8),
            // Accept any cert (homelab gear is self-signed) and skip online revocation while connecting: that can hang.
            SslOptions =
            {
                // Full TLS handshake every time: Netflix never answers on a resumed session, so every second connection hung.
                AllowTlsResume = false,
                RemoteCertificateValidationCallback = SiteCerts.Note, // accepts any, and notes when it runs out for the cards
                CertificateChainPolicy = new System.Security.Cryptography.X509Certificates.X509ChainPolicy
                {
                    DisableCertificateDownloads = true,
                    RevocationMode = System.Security.Cryptography.X509Certificates.X509RevocationMode.NoCheck,
                },
            },
        };
        if (guarded)
        {
            // Every connection is checked, so a redirect or a DNS name can't lead back to this server.
            handler.ConnectCallback = async (context, stop) =>
            {
                var host = context.DnsEndPoint.Host;
                var found = await Dns.GetHostAddressesAsync(host, stop);
                var allowed = found.Where(a => !Refused(a)).ToArray();
                if (allowed.Length == 0)
                {
                    throw found.Length > 0 ? new RefusedSite(host) : new SocketException((int) SocketError.HostNotFound);
                }
                var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                try
                {
                    await socket.ConnectAsync(allowed, context.DnsEndPoint.Port, stop);
                    return new NetworkStream(socket, ownsSocket: true);
                }
                catch
                {
                    socket.Dispose();
                    throw;
                }
            };
        }
        var http = new HttpClient(handler) { Timeout = CheckFor };
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"RabbidLab/{Product.Version}");
        http.DefaultRequestHeaders.Accept.ParseAdd("text/html,image/*;q=0.9,*/*;q=0.8");
        return http;
    }

    /// <summary>Reads the body up to the limit; null if bigger. For a page (upTo) it stops at the end of the head once that has a title or icon (Yahoo Finance's 1.5 MB page has both in the first 80 KB). Anything else that declares a bigger size isn't fetched.</summary>
    private static async Task<byte[]?> Read(HttpResponseMessage answer, int limit, CancellationToken stop, bool upTo = false)
    {
        var said = answer.Content.Headers.ContentLength;
        if (!upTo && said > limit)
        {
            return null;
        }
        await using var stream = await answer.Content.ReadAsStreamAsync(stop);
        using var into = new MemoryStream(said is > 0 ? (int) Math.Min(said.Value, limit) : 16384);
        var buffer = new byte[16384];
        int n;
        while ((n = await stream.ReadAsync(buffer, stop)) > 0)
        {
            if (into.Length + n > limit)
            {
                return upTo && into.Length > 0 ? into.ToArray() : null;
            }
            var from = (int) Math.Max(0, into.Length - 6);
            into.Write(buffer, 0, n);
            // The head has a title or icon in it, parsed the way the lookup does (vCenter's title is only set by script).
            if (upTo && Find(into.GetBuffer(), from, (int) into.Length, "</head") is var end and >= 0
                && System.Text.Encoding.UTF8.GetString(into.GetBuffer(), 0, end) is var head && (Named(head) is not null || IconLinkTag.IsMatch(head)))
            {
                return into.GetBuffer().AsSpan(0, end).ToArray();
            }
        }
        return into.ToArray();
    }

    /// <summary>Where some ASCII text starts in bytes from..to, any case; -1 when it isn't there.</summary>
    private static int Find(byte[] b, int from, int to, string text)
    {
        for (var i = from; i <= to - text.Length; i++)
        {
            var k = 0;
            while (k < text.Length && (b[i + k] | 0x20) == (text[k] | 0x20))
            {
                k++;
            }
            if (k == text.Length)
            {
                return i;
            }
        }
        return -1;
    }

    /// <summary>A page's HTML, its final URL, and whether the status was OK. A page that only redirects by script or meta (ESXi's front page to /ui) is followed, twice at most.</summary>
    private static async Task<(string Html, Uri Where, bool Ok)> Page(HttpClient http, Uri at, CancellationToken stop)
    {
        for (var hop = 0; ; hop++)
        {
            using var answer = await http.GetAsync(at, HttpCompletionOption.ResponseHeadersRead, stop);
            var html = await Read(answer, MaxPage, stop, upTo: true) is { } bytes ? System.Text.Encoding.UTF8.GetString(bytes) : "";
            var where = answer.RequestMessage?.RequestUri ?? at;
            if (hop < 2 && Refresh(html, where) is { } next)
            {
                at = next;
                continue;
            }
            return (html, where, answer.IsSuccessStatusCode);
        }
    }

    // Where a meta refresh sends the browser: <meta http-equiv="refresh" content="0;URL='/ui'">.
    private static Uri? Refresh(string html, Uri page)
    {
        foreach (Match m in Regex.Matches(html, @"<meta\b[^>]*>", RegexOptions.IgnoreCase))
        {
            if (string.Equals(Attr(m.Value, "http-equiv"), "refresh", StringComparison.OrdinalIgnoreCase)
                && Regex.Match(Attr(m.Value, "content") ?? "", @"url\s*=\s*['""]?([^'"";>\s]+)", RegexOptions.IgnoreCase) is { Success: true } to
                && Uri.TryCreate(page, to.Groups[1].Value, out var next) && next.Scheme is "http" or "https" && next != page)
            {
                return next;
            }
        }
        return null;
    }

    // The first link on the page to another page of the same site.
    private static Uri? FirstLink(string html, Uri page)
    {
        foreach (Match m in Regex.Matches(html, @"<a\b[^>]*>", RegexOptions.IgnoreCase))
        {
            if (Attr(m.Value, "href") is { Length: > 0 } href && !href.StartsWith('#') && Uri.TryCreate(page, href, out var next) && next.Scheme is "http" or "https"
                && next.Host == page.Host && next.Port == page.Port && next.AbsolutePath != page.AbsolutePath)
            {
                return next;
            }
        }
        return null;
    }

    private static string? Named(string html) => Meta(html, "application-name") ?? Meta(html, "og:site_name") ?? Title(html);

    /// <summary>The machine's name from reverse DNS, without the domain: esxi01 for 192.168.2.21. Null if there is no PTR, or for this computer.</summary>
    private static async Task<string?> Machine(string? ip, CancellationToken stop)
    {
        if (!IPAddress.TryParse(ip, out var address) || IPAddress.IsLoopback(address))
        {
            return null;
        }
        try
        {
            using var cut = CancellationTokenSource.CreateLinkedTokenSource(stop);
            cut.CancelAfter(TimeSpan.FromSeconds(2));
            var name = (await Dns.GetHostEntryAsync(address.ToString(), cut.Token)).HostName;
            return IPAddress.TryParse(name, out _) || name.Length == 0 ? null : name.Split('.')[0];
        }
        catch (Exception e) when (e is SocketException or OperationCanceledException or ArgumentException)
        {
            return null;
        }
    }

    // A title a script fills in (vCenter's is " + ID_VC_Welcome + ") is no name.
    private static string? Title(string html) =>
        Regex.Match(html, @"<title[^>]*>(.*?)</title>", RegexOptions.IgnoreCase | RegexOptions.Singleline) is { Success: true } m
        && Words(m.Groups[1].Value) is { } title && !Regex.IsMatch(title, @"[""']\s*\+|\+\s*[""']|\{\{|\$\{|<%") ? title : null;

    private static string? Meta(string html, string name)
    {
        foreach (Match m in Regex.Matches(html, @"<meta\b[^>]*>", RegexOptions.IgnoreCase))
        {
            var tag = m.Value;
            if (string.Equals(Attr(tag, "name") ?? Attr(tag, "property"), name, StringComparison.OrdinalIgnoreCase) && Attr(tag, "content") is { } content)
            {
                return Words(content);
            }
        }
        return null;
    }

    private static string? Attr(string tag, string name) =>
        Regex.Match(tag, $@"\b{name}\s*=\s*(?:""([^""]*)""|'([^']*)'|([^\s>]+))", RegexOptions.IgnoreCase) is { Success: true } m
            ? WebUtility.HtmlDecode(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Success ? m.Groups[2].Value : m.Groups[3].Value) : null;

    private static string? Words(string text)
    {
        var s = Regex.Replace(WebUtility.HtmlDecode(text), @"\s+", " ").Trim();
        return s.Length == 0 ? null : s.Length > 200 ? s[..200] : s;
    }

    /// <summary>The site's best icon as a data: URL: the page's tab icon, else apple-touch, else /favicon.ico and the usual paths. Six tries max. only: just the picture at page. same: also report whether the site serves that icon.</summary>
    private static async Task<(string? Icon, string? From, bool Saw)> Icon(HttpClient http, string html, Uri page, CancellationToken stop, bool only = false, string? same = null)
    {
        (string Icon, string From)? chosen = null;
        var saw = false;
        // The first that works is the one; when asked about another, the rest are read until it turns up.
        bool Found(string icon, string from)
        {
            chosen ??= (icon, from);
            saw |= icon == same;
            return same is null || saw;
        }
        List<string> listed = only ? [page.ToString()] : [.. Regex.Matches(html, @"<link\b[^>]*>", RegexOptions.IgnoreCase).Select(m => m.Value)
            .Select(tag => (Rel: Attr(tag, "rel")?.ToLowerInvariant() ?? "", Href: Attr(tag, "href"), Sizes: Attr(tag, "sizes"), Type: Attr(tag, "type")))
            .Where(l => l.Href is { Length: > 0 } && (l.Rel.Split(' ').Contains("icon") || l.Rel.Contains("apple-touch-icon")))
            .OrderByDescending(l => l.Rel.Split(' ').Contains("icon")) // what the browser tab shows; a phone's home-screen icon is often another design (Plex's is white on black)
            .ThenByDescending(l => l.Type == "image/svg+xml" || (l.Href ?? "").EndsWith(".svg", StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(l => int.TryParse(l.Sizes?.Split('x')[0], out var s) ? s : 0)
            .Select(l => l.Href!),
            // Usual icon paths when the page lists none. An iDRAC 8 redirects by script and keeps its icon in /images.
            "/favicon.ico", "/favicon.png", "/images/favicon.png", "/images/favicon.ico"];
        // TrueNAS sets its tab icon by script (black or white) and lists only the black one. Use the white one: it reads on a dark tile.
        if (!only && html.Contains("id=\"main-page-title\"", StringComparison.OrdinalIgnoreCase))
        {
            listed.Insert(0, "assets/images/truenas_ondark_favicon.png");
        }
        var tries = listed.Distinct().Take(6).ToList();
        string[] guesses = ["/favicon.ico", "/favicon.png", "/images/favicon.png", "/images/favicon.ico"];
        for (var i = 0; i < tries.Count; i++)
        {
            var href = tries[i];
            // Asked about another icon, only the ones the page lists are compared: never a guess, once there's an icon.
            if (same is not null && chosen is not null && guesses.Contains(href))
            {
                break;
            }
            if (href.StartsWith("data:image/", StringComparison.Ordinal))
            {
                if (href.IndexOf(',') is var comma && (comma < 0 || comma == href.Length - 1))
                {
                    continue; // an empty one, as an iDRAC's error page lists
                }
                if (href.Length <= MaxIcon && Found(href, "the page itself"))
                {
                    break;
                }
                continue;
            }
            if (!Uri.TryCreate(page, href, out var at) || at.Scheme is not ("http" or "https"))
            {
                continue;
            }
            try
            {
                using var answer = await http.GetAsync(at, HttpCompletionOption.ResponseHeadersRead, stop);
                // A web page where an icon was asked for (Netflix sends /favicon.png to its 2 MB home page) isn't read at all.
                if (!answer.IsSuccessStatusCode || answer.Content.Headers.ContentType?.MediaType == "text/html"
                    || await Read(answer, MaxIconFile, stop) is not { Length: > 0 } bytes)
                {
                    continue;
                }
                var kind = Kind(bytes, answer.Content.Headers.ContentType?.MediaType);
                var (picture, type) = kind == "image/x-icon" && bytes.Length > MaxIcon ? OneIcon(bytes) : (bytes, kind);
                if (type is not null && picture.Length <= MaxIcon)
                {
                    if (Found($"data:{type};base64,{Convert.ToBase64String(picture)}", only ? "DuckDuckGo's icon service" : at.AbsolutePath))
                    {
                        break;
                    }
                    continue;
                }
                // Icon too big to store (Pelican's .ico is 260 KB): try the same name as .svg or .png.
                if (kind is not null && !only && at.AbsolutePath.LastIndexOf('.') is var dot and > 0)
                {
                    tries.InsertRange(i + 1, new[] { ".svg", ".png" }.Select(e => at.AbsolutePath[..dot] + e).Where(p => !tries.Contains(p)));
                }
            }
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException)
            {
                // The next one; out of time, the site goes without an icon.
            }
        }
        return (chosen?.Icon, chosen?.From, saw);
    }

    /// <summary>Cuts a big .ico down to its largest image that fits: a PNG entry as PNG, otherwise a one-image .ico.</summary>
    private static (byte[] Bytes, string? Type) OneIcon(byte[] b)
    {
        var count = b[4] | b[5] << 8;
        (int Entry, int Side, int At, int Size)? best = null;
        for (var i = 0; i < count && 6 + (i + 1) * 16 <= b.Length; i++)
        {
            var e = 6 + i * 16;
            var side = b[e] == 0 ? 256 : b[e];
            var size = (long) BitConverter.ToUInt32(b, e + 8);
            var at = (long) BitConverter.ToUInt32(b, e + 12);
            if (size > 0 && size <= MaxIcon - 22 && at + size <= b.Length && (best is null || side > best.Value.Side))
            {
                best = (e, side, (int) at, (int) size);
            }
        }
        if (best is not { } pick)
        {
            return (b, null);
        }
        var data = b.AsSpan(pick.At, pick.Size).ToArray();
        if (data.Length > 4 && data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4E && data[3] == 0x47)
        {
            return (data, "image/png");
        }
        var one = new byte[22 + data.Length];
        one[2] = 1; // an icon, not a cursor
        one[4] = 1; // of one picture
        Array.Copy(b, pick.Entry, one, 6, 16);
        BitConverter.GetBytes(22u).CopyTo(one, 18);
        data.CopyTo(one, 22);
        return (one, "image/x-icon");
    }

    /// <summary>Image type by magic bytes (servers often send the wrong Content-Type). Null if it isn't an image.</summary>
    private static string? Kind(byte[] b, string? said)
    {
        if (b.Length > 4 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47)
        {
            return "image/png";
        }
        if (b.Length > 4 && b[0] == 0 && b[1] == 0 && b[2] == 1 && b[3] == 0)
        {
            // Only one a browser can draw: it lists a picture, and that picture is all there.
            return b.Length >= 22 && (b[4] | b[5] << 8) > 0 && BitConverter.ToUInt32(b, 14) > 0
                && (ulong) BitConverter.ToUInt32(b, 18) + BitConverter.ToUInt32(b, 14) <= (ulong) b.Length ? "image/x-icon" : null;
        }
        if (b.Length > 3 && b[0] == 0xFF && b[1] == 0xD8)
        {
            return "image/jpeg";
        }
        if (b.Length > 4 && b[0] == 'G' && b[1] == 'I' && b[2] == 'F')
        {
            return "image/gif";
        }
        if (b.Length > 12 && b[0] == 'R' && b[1] == 'I' && b[2] == 'F' && b[3] == 'F' && b[8] == 'W' && b[9] == 'E' && b[10] == 'B' && b[11] == 'P')
        {
            return "image/webp";
        }
        // An SVG has an svg element near its start, whatever the server calls it.
        var start = System.Text.Encoding.UTF8.GetString(b, 0, Math.Min(b.Length, 4096)).TrimStart();
        return start.StartsWith("<svg", StringComparison.OrdinalIgnoreCase) || (start.StartsWith('<') && start.Contains("<svg", StringComparison.OrdinalIgnoreCase)
            && (said == "image/svg+xml" || start.StartsWith("<?xml", StringComparison.Ordinal))) ? "image/svg+xml" : null;
    }

    /// <summary>Whether an address is on a private network, like the lab's: an internet site's IP says nothing worth showing.</summary>
    private static bool OnLan(string ip)
    {
        if (!IPAddress.TryParse(ip, out var a))
        {
            return false;
        }
        if (a.AddressFamily != AddressFamily.InterNetwork)
        {
            return a.IsIPv6UniqueLocal;
        }
        var b = a.GetAddressBytes();
        return b[0] == 10 || (b[0] == 172 && b[1] is >= 16 and < 32) || (b[0] == 192 && b[1] == 168) || (b[0] == 100 && b[1] is >= 64 and < 128);
    }

    /// <summary>True if the IP is public: not the lab's network, this computer or link-local. Only public hosts are looked up elsewhere.</summary>
    private static bool Public(string ip) =>
        IPAddress.TryParse(ip, out var a) && !OnLan(ip) && !IPAddress.IsLoopback(a) && !a.IsIPv6LinkLocal && !a.IsIPv6SiteLocal
        && !(a.AddressFamily == AddressFamily.InterNetwork && a.GetAddressBytes() is [169, 254, ..] or [0, ..]);

    /// <summary>The host's IPv4 address (or IPv6 when that's all it has); the host itself when it's already an address.</summary>
    private static async Task<string?> Ip(string host, CancellationToken stop)
    {
        if (IPAddress.TryParse(host.Trim('[', ']'), out var ip))
        {
            return ip.ToString();
        }
        try
        {
            using var cut = CancellationTokenSource.CreateLinkedTokenSource(stop);
            cut.CancelAfter(TimeSpan.FromSeconds(3));
            var found = await Dns.GetHostAddressesAsync(host, cut.Token);
            return (found.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork) ?? found.FirstOrDefault())?.ToString();
        }
        catch (Exception e) when (e is SocketException or OperationCanceledException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>The address as a URL, with http:// added when it has no scheme; null when it can't be one.</summary>
    public static string? Clean(string? address)
    {
        var a = address?.Trim() ?? "";
        if (a.Length == 0 || a.Length > 2000)
        {
            return null;
        }
        if (!Regex.IsMatch(a, "^[a-zA-Z][a-zA-Z0-9+.-]*://"))
        {
            a = "http://" + a;
        }
        return Uri.TryCreate(a, UriKind.Absolute, out var u) && u.Host.Length > 0 && u.Scheme is not ("javascript" or "data" or "file" or "vbscript") ? u.ToString() : null;
    }

    internal static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}

/// <summary>A link to save. Who: "all" (or null), "roles" with Roles, or "me" for a private link. Catalog: the admin portal it came from.</summary>
public sealed record LinkForm(string? Name, string? Url, string? Description, string? Address, string? Group, string? Icon, int? Place = null, string? IconFrom = null, LinkWatch? Watch = null,
    string? Who = null, List<string>? Roles = null, string? Catalog = null);

public sealed record LinkHideForm(string? Id, bool Hidden);

/// <summary>Watch it: a sensor checks the link and alerts by the chosen alert type (null keeps its own or the default). Off removes the sensor.</summary>
public sealed record LinkWatch(bool On, string? Type = null);

public sealed record LinkArrangeForm(string? Group, List<string>? Ids);

public sealed record LinkChecksForm(int? Every, int? DownAfter, bool? Describe = null);

/// <summary>Links export: the links (no ids, so they are new wherever imported), groups in order, check intervals.</summary>
public sealed record LinksExport(string? Kind, int? Version, DateTime? Exported, LinkChecksForm? Checks, List<string>? Groups, List<LinkForm>? Links)
{
    public const string Is = "rabbidlab-links";
}

/// <summary>Import result: links and groups added, links skipped as already here, links refused, and whether check intervals were set.</summary>
public sealed record LinksImported(int Links, int Groups, int Skipped, int Refused, bool Checks);

/// <summary>What Refresh filled in (icon, description, IP), or why the site couldn't be read if nothing was.</summary>
public sealed record LinkRefreshed(Link Link, List<string> Changed, string? Problem);


public static class LinksApi
{
    private static readonly JsonSerializerOptions FileJson = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public static void MapLinksApi(this WebApplication app)
    {
        app.MapGet("/api/links", (HttpContext context, Links links) =>
            !Access.Can(context, Permissions.LinksView) ? Access.NotAllowed()
            : Results.Ok(Listed(links, context)));

        // Admin portals: which of the catalogue's sites have an icon of their own, and whether more are being pulled.
        app.MapGet("/api/links/portals/icons", (HttpContext context, PortalIcons icons) =>
        {
            if (!Access.Can(context, Permissions.LinksView))
            {
                return Access.NotAllowed();
            }
            var (own, pulling) = icons.Now();
            return Results.Ok(new { icons = own, pulling });
        });

        // One portal icon. The URL carries the icon's stamp so the browser caches it. A site's SVG is served sandboxed (CSP), so opening it runs nothing.
        app.MapGet("/api/links/portals/icons/{host}", (string host, HttpContext context, PortalIcons icons) =>
        {
            if (!Access.Can(context, Permissions.LinksView))
            {
                return Access.NotAllowed();
            }
            if (icons.Get(host) is not { } icon)
            {
                return Results.NotFound();
            }
            context.Response.Headers.CacheControl = "private, max-age=31536000, immutable";
            context.Response.Headers.ContentSecurityPolicy = "default-src 'none'; style-src 'unsafe-inline'; sandbox";
            return Results.Bytes(icon.Bytes, icon.Type);
        });

        app.MapPost("/api/links/groups", (GroupForm form, HttpContext context, Links links, ActivityLog log) =>
        {
            if (Access.RefuseUnless(context, Permissions.LinksEdit) is { } refused)
            {
                return refused;
            }
            if (links.AddGroup(form.Name) is { } problem)
            {
                return Results.BadRequest(new { error = problem });
            }
            log.Record(context, "links", "link.group.add", $"Created the group {form.Name!.Trim()} on Links");
            return Results.Ok(Listed(links, context));
        });

        app.MapPost("/api/links/groups/rename", (GroupForm form, HttpContext context, Links links, ActivityLog log) =>
        {
            if (Access.RefuseUnless(context, Permissions.LinksEdit) is { } refused)
            {
                return refused;
            }
            if (links.RenameGroup(form.Name, form.To) is { } problem)
            {
                return Results.BadRequest(new { error = problem });
            }
            log.Record(context, "links", "link.group.rename", $"Renamed the group {form.Name!.Trim()} to {form.To!.Trim()} on Links");
            return Results.Ok(Listed(links, context));
        });

        app.MapPost("/api/links/groups/delete", (GroupForm form, HttpContext context, Links links, ActivityLog log) =>
        {
            if (Access.RefuseUnless(context, Permissions.LinksEdit) is { } refused)
            {
                return refused;
            }
            if (links.DeleteGroup(form.Name) is not { } moved)
            {
                return Results.NotFound(new { error = "Group not found. It may have been deleted." });
            }
            log.Record(context, "links", "link.group.delete", $"Deleted the group {form.Name!.Trim()} from Links" + (moved > 0 ? $" ({moved} link{(moved == 1 ? "" : "s")} moved to no group)" : ""));
            return Results.Ok(Listed(links, context));
        });

        app.MapPost("/api/links/groups/order", (GroupForm form, HttpContext context, Links links, ActivityLog log) =>
        {
            if (Access.RefuseUnless(context, Permissions.LinksEdit) is { } refused)
            {
                return refused;
            }
            links.OrderGroups(form.Names);
            log.Record(context, "links", "link.group.order", "Reordered the groups on Links");
            return Results.Ok(Listed(links, context));
        });

        // A link a sensor watches takes its dot from the sensor, and isn't checked twice.
        app.MapGet("/api/links/states", async (HttpContext context, Links links, Sensors sensors) =>
        {
            if (!Access.Can(context, Permissions.LinksView))
            {
                return Access.NotAllowed();
            }
            return Results.Ok(StatesFor(context, links, sensors, await links.States(context.RequestAborted, sensors.Has)));
        });

        // Check now: every link checked at once, then the states as above.
        app.MapPost("/api/links/check", async (HttpContext context, Links links, Sensors sensors) =>
        {
            if (Access.RefuseUnless(context, Permissions.LinksView) is { } refused)
            {
                return refused;
            }
            return Results.Ok(StatesFor(context, links, sensors, await links.CheckNow(context.RequestAborted, sensors.Has)));
        });

        app.MapPost("/api/links/checks", async (LinkChecksForm form, HttpContext context, Links links, ActivityLog log) =>
        {
            if (Access.RefuseUnless(context, Permissions.LinksEdit) is { } refused)
            {
                return refused;
            }
            // Describing known products: turned on, the links here get theirs before the answer; off, they lose them.
            if (form.Describe is { } describe)
            {
                links.SetDescribe(describe);
                log.Record(context, "links", "link.describe", $"{(describe ? "Enabled" : "Disabled")} auto-filled descriptions on Links");
                if (describe)
                {
                    await links.Describing().WaitAsync(context.RequestAborted);
                }
                if (form.Every is null && form.DownAfter is null)
                {
                    return Results.Ok(Listed(links, context));
                }
            }
            if (links.SetChecks(form.Every, form.DownAfter) is { } problem)
            {
                return Results.BadRequest(new { error = problem });
            }
            var (every, after) = links.Checks();
            log.Record(context, "links", "link.checks", $"Set Links to check every {Span(every)} and mark a link down {(after == 0 ? "on the first failed check" : $"after {Span(after)} with no response")}");
            return Results.Ok(Listed(links, context));
        });

        // A link dragged to another place: the group it lands in, and that group's links in their new order.
        app.MapPost("/api/links/arrange", (LinkArrangeForm form, HttpContext context, Links links, ActivityLog log) =>
        {
            if (Access.RefuseUnless(context, Permissions.LinksEdit) is { } refused)
            {
                return refused;
            }
            if (links.Arrange(form.Group, form.Ids) is { } problem)
            {
                return Results.BadRequest(new { error = problem });
            }
            log.Record(context, "links", "link.arrange", string.IsNullOrWhiteSpace(form.Group) ? "Arranged the links with no group on Links" : $"Arranged the links in {form.Group.Trim()} on Links");
            return Results.Ok(Listed(links, context));
        });

        // Everything on Links as a file to keep, and a file like it brought in beside what's here.
        app.MapGet("/api/links/export", (HttpContext context, Links links, ActivityLog log, TimeProvider clock) =>
        {
            if (!Access.Can(context, Permissions.LinksEdit))
            {
                return Access.NotAllowed();
            }
            log.Record(context, "links", "link.export", "Exported Links to a file");
            return Results.File(JsonSerializer.SerializeToUtf8Bytes(links.Export(), FileJson), "application/json", $"rabbidlab-links-{clock.GetLocalNow():yyyy-MM-dd}.json");
        });

        app.MapPost("/api/links/import", (LinksExport file, HttpContext context, Links links, ActivityLog log) =>
        {
            if (Access.RefuseUnless(context, Permissions.LinksEdit) is { } refused)
            {
                return refused;
            }
            if (links.Import(file, ActivityLog.Who(context)) is not { } done)
            {
                return Results.BadRequest(new { error = "The file is not a Rabbid Lab Links export." });
            }
            log.Record(context, "links", "link.import", $"Imported {done.Links} link{(done.Links == 1 ? "" : "s")} and {done.Groups} group{(done.Groups == 1 ? "" : "s")} to Links from a file");
            return Results.Ok(new { done.Links, done.Groups, done.Skipped, done.Refused, done.Checks, now = Listed(links, context) });
        });

        // A new link's name, description, address and icon, read from the site.
        app.MapPost("/api/links/look", async (LinkForm form, HttpContext context, Links links, SettingsStore settings) =>
            Access.RefuseUnless(context, Access.Can(context, Permissions.LinksEdit) ? Permissions.LinksEdit : Permissions.LinksOwn) is { } refused ? refused
            : Results.Ok(DevTools.On(settings) && DevTools.IsTest(form.Url) ? await DevTools.Look(form.Url!, context.RequestAborted)
                : await Links.Look(form.Url, context.RequestAborted, describe: links.Describes())));

        // Hiding a link from your own page, or showing it again: it stays for everyone else, and isn't logged.
        app.MapPost("/api/links/hide", (LinkHideForm form, HttpContext context, Links links) =>
        {
            if (Access.RefuseUnless(context, Permissions.LinksView) is { } refused)
            {
                return refused;
            }
            var v = ViewerOf(context);
            if (links.All().FirstOrDefault(l => l.Id == form.Id) is not { } link || !v.Sees(link) || !links.Hide(v.Person, link.Id, form.Hidden))
            {
                return Results.NotFound(new { error = "Link not found. It may have been deleted." });
            }
            return Results.Ok(Listed(links, context));
        });

        // Opening a link from Links: noted for that person alone, for their card's Last opened and Opened this week. Not logged.
        app.MapPost("/api/links/{id}/opened", (string id, HttpContext context, Links links, LinkOpens opens) =>
        {
            if (Access.RefuseUnless(context, Permissions.LinksView) is { } refused)
            {
                return refused;
            }
            var v = ViewerOf(context);
            return links.All().FirstOrDefault(l => l.Id == id) is { } link && v.Sees(link) ? Results.Ok(opens.Opened(v.Person, link.Id))
                : Results.NotFound(new { error = "Link not found. It may have been deleted." });
        });

        // Your own layout of Links: the view, or a link's size on the board. Only for you, and not logged.
        app.MapPost("/api/links/layout", (LinkLayoutForm form, HttpContext context, Links links, LinkLayouts looks) =>
        {
            if (Access.RefuseUnless(context, Permissions.LinksView) is { } refused)
            {
                return refused;
            }
            var v = ViewerOf(context);
            var seen = links.All().Where(v.Sees).Select(l => l.Id).ToHashSet();
            try
            {
                return Results.Ok(looks.Set(v.Person, form, seen.Contains));
            }
            catch (ToolProblem e)
            {
                return Results.BadRequest(new { error = e.Message });
            }
        });

        app.MapPost("/api/links", (LinkForm form, HttpContext context, Links links, Sensors sensors, ActivityLog log, SettingsStore settings) => Save(null, form, context, links, sensors, log, settings));

        app.MapPost("/api/links/{id}", (string id, LinkForm form, HttpContext context, Links links, Sensors sensors, ActivityLog log, SettingsStore settings) => Save(id, form, context, links, sensors, log, settings));

        // Fills in what a link is missing from its site: one link a call, so the page can show how far along it is.
        app.MapPost("/api/links/{id}/refresh", async (string id, HttpContext context, Links links, ActivityLog log) =>
        {
            var v = ViewerOf(context);
            if (links.All().FirstOrDefault(l => l.Id == id) is not { } was || !v.Sees(was))
            {
                return Results.NotFound(new { error = "Link not found. It may have been deleted." });
            }
            if (RefuseChange(context, was, v) is { } refused)
            {
                return refused;
            }
            using var budget = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
            budget.CancelAfter(TimeSpan.FromSeconds(8)); // a slow site holds a refresh up this long at most
            if (await links.Refresh(id, budget.Token) is not { } done)
            {
                return Results.NotFound(new { error = "Link not found. It may have been deleted." });
            }
            var c = done.Changed;
            if (c.Count > 0)
            {
                log.Record(context, "links", "link.refresh", $"Refreshed the {string.Join(", ", c.SkipLast(1))}{(c.Count > 1 ? " and " : "")}{c[^1]} of {(done.Link.Owner is null ? done.Link.Name : "a link of their own")}");
            }
            return Results.Ok(new { link = done.Link, changed = c, problem = done.Problem });
        });

        // Watch links in select mode: ticked links each get a sensor with the chosen alert type (other settings as for a new sensor); unticked ones lose theirs. Non-web links are left alone.
        app.MapPost("/api/links/watch", (WatchManyForm form, HttpContext context, Links links, Sensors sensors, ActivityLog log) =>
        {
            if ((Access.RefuseUnless(context, Permissions.LinksEdit) ?? Access.RefuseUnless(context, Permissions.SensorsEdit)) is { } refused)
            {
                return refused;
            }
            var who = ActivityLog.Who(context);
            var all = links.All().Where(l => l.Owner is null).ToDictionary(l => l.Id); // a sensor is everyone's, so never for a link only one person sees
            var (watched, stopped, skipped) = (0, 0, new List<string>());
            foreach (var l in (form.Watch ?? []).Distinct().Select(all.GetValueOrDefault).OfType<Link>().Where(l => l.Sensor is null || !sensors.Has(l.Sensor)))
            {
                if (sensors.CanWatch(null, l.Url) is { } why)
                {
                    skipped.Add($"{l.Name}: {why}");
                    continue;
                }
                var (sensor, failed) = sensors.Watch(null, l.Name, l.Url, l.Group, form.Type, who);
                if (sensor is null)
                {
                    skipped.Add($"{l.Name}: {failed}");
                    continue;
                }
                links.SetSensor(l.Id, sensor);
                watched++;
            }
            foreach (var l in (form.Unwatch ?? []).Distinct().Select(all.GetValueOrDefault).OfType<Link>().Where(l => l.Sensor is not null))
            {
                sensors.Delete(l.Sensor!);
                links.SetSensor(l.Id, null);
                stopped++;
            }
            if (watched + stopped > 0)
            {
                log.Record(context, "links", "link.watch", string.Join(", ", new[] { watched > 0 ? $"Turned alerts on for {watched} link{(watched == 1 ? "" : "s")}" : "", stopped > 0 ? $"{(watched > 0 ? "off for" : "Turned alerts off for")} {stopped}" : "" }.Where(s => s.Length > 0)));
            }
            return Results.Ok(new { watched, stopped, skipped });
        });

        // Someone's own link is theirs to delete, even once their roles no longer let them add one.
        app.MapPost("/api/links/{id}/delete", (string id, HttpContext context, Links links, Sensors sensors, LinkOpens opens, LinkLayouts looks, ActivityLog log) =>
        {
            var v = ViewerOf(context);
            if (links.All().FirstOrDefault(l => l.Id == id) is not { } link || !v.Sees(link))
            {
                return Results.NotFound(new { error = "Link not found. It may have been deleted." });
            }
            if (Access.RefuseUnless(context, link.Owner is null ? Permissions.LinksEdit : Permissions.LinksView) is { } refused)
            {
                return refused;
            }
            if (links.Delete(id) is not { } gone)
            {
                return Results.NotFound(new { error = "Link not found. It may have been deleted." });
            }
            log.Record(context, "links", "link.delete", gone.Owner is null ? $"Deleted {gone.Name} from Links" : "Deleted a link of their own from Links");
            opens.Forget(gone.Id);
            looks.Forget(gone.Id);
            // The sensor that watched it was made for it, and goes with it.
            if (gone.Sensor is { } watcher && sensors.Delete(watcher) is { } sensor)
            {
                log.Record(context, "sensors", "sensor.delete", $"Deleted the sensor {sensor.Name}, which watched the deleted link");
            }
            return Results.Ok();
        });
    }

    // Who is asking: the person, their current roles, and whether they manage links (and so see every role's links).
    private sealed record Viewer(string Person, IReadOnlySet<string> Roles, bool Manages, bool Preview)
    {
        // A link only its person sees stays that way in a preview of them.
        public bool Sees(Link l) => !(Preview && l.Owner is not null) && Links.Sees(l, Person, Roles, Manages);
    }

    private static Viewer ViewerOf(HttpContext context)
    {
        var who = Who.Of(context.User);
        var roles = context.RequestServices.GetRequiredService<Roles>().Of(who).Select(r => r.Id).ToHashSet();
        return new(UserKeys.PersonOf(who), roles, Access.Can(context, Permissions.LinksEdit), who.As is not null);
    }

    /// <summary>The links this person has on their Links page: what they may see, without the ones they hid.</summary>
    internal static IEnumerable<Link> SeenBy(HttpContext context, Links links)
    {
        var v = ViewerOf(context);
        var hidden = links.HiddenOf(v.Person).ToHashSet();
        return links.All().Where(l => v.Sees(l) && !hidden.Contains(l.Id));
    }

    // The states this person may see: a watched link's from its sensor, with its certificate.
    private static LinkStates StatesFor(HttpContext context, Links links, Sensors sensors, LinkStates now)
    {
        var v = ViewerOf(context);
        var at = context.RequestServices.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime;
        foreach (var l in links.All())
        {
            if (!v.Sees(l))
            {
                now.States.Remove(l.Id); // someone else's own link, or a role's they don't have
                continue;
            }
            if (l.Sensor is { } id && (sensors.AsLink(id) ?? now.States.GetValueOrDefault(l.Id)) is { } state)
            {
                now.States[l.Id] = state with { Alert = sensors.AlertOf(id) };
            }
            if (now.States.TryGetValue(l.Id, out var s) && SiteCerts.Of(l.Url, at) is { } cert)
            {
                now.States[l.Id] = s with { Cert = cert };
            }
        }
        return now;
    }

    // Groups in order and the links this person sees: by group, then name, ungrouped last. Plus the ones they hid, and the roles a link can be for.
    internal static object Listed(Links links, HttpContext context)
    {
        var v = ViewerOf(context);
        var groups = links.Groups();
        var (every, downAfter) = links.Checks();
        var place = groups.Select((g, i) => (g, i)).ToDictionary(p => p.g, p => p.i, StringComparer.OrdinalIgnoreCase);
        return new
        {
            links = links.All().Where(v.Sees).OrderBy(l => l.Group is { } g && place.TryGetValue(g, out var at) ? at : int.MaxValue).ThenBy(l => l.Place ?? int.MaxValue).ThenBy(l => l.Name, StringComparer.OrdinalIgnoreCase),
            groups,
            checks = new { every, downAfter, describe = links.Describes() },
            revision = links.Revision,
            hidden = links.HiddenOf(v.Person),
            opened = context.RequestServices.GetRequiredService<LinkOpens>().Of(v.Person),
            layout = context.RequestServices.GetRequiredService<LinkLayouts>().Of(v.Person),
            me = v.Person,
            roles = context.RequestServices.GetRequiredService<Roles>().Snapshot().Roles.Where(r => r.Id is not (Roles.Admin or Roles.User)).Select(r => new { id = r.Id, name = r.Name, color = r.Color }),
        };
    }

    // Changing a link: a private one needs Add links only you see (and ownership), any other needs Manage links.
    private static IResult? RefuseChange(HttpContext context, Link link, Viewer v) =>
        link.Owner is null ? Access.RefuseUnless(context, Permissions.LinksEdit)
        : link.Owner == v.Person ? Access.RefuseUnless(context, Permissions.LinksOwn) : Results.NotFound(new { error = "Link not found. It may have been deleted." });

    private static string Span(int seconds) => seconds < 60 ? $"{seconds} seconds" : seconds == 60 ? "minute" : $"{seconds / 60} minutes";

    private static IResult Save(string? id, LinkForm form, HttpContext context, Links links, Sensors sensors, ActivityLog log, SettingsStore settings)
    {
        var v = ViewerOf(context);
        var old = id is null ? null : links.All().FirstOrDefault(l => l.Id == id);
        if (id is not null && (old is null || !v.Sees(old)))
        {
            return Results.NotFound(new { error = "Link not found. It may have been deleted." });
        }
        // A private link needs Add links only you see. One for everyone or for roles needs Manage links, and so does making a shared link private.
        var mine = form.Who == "me";
        if (mine && v.Preview)
        {
            return Previews.Refused();
        }
        if (mine && old is { Owner: { } owner } && owner != v.Person)
        {
            return Results.NotFound(new { error = "Link not found. It may have been deleted." });
        }
        if (((mine ? Access.RefuseUnless(context, Permissions.LinksOwn) : null) ?? (!mine || old is { Owner: null } ? Access.RefuseUnless(context, Permissions.LinksEdit) : null)) is { } refused)
        {
            return refused;
        }
        // Groups are everyone's: someone who doesn't manage links puts theirs in one that's there.
        if (!v.Manages && Links.Blank(form.Group) is { } group && !links.Groups().Contains(group, StringComparer.OrdinalIgnoreCase))
        {
            return Results.BadRequest(new { error = "Select one of the groups on Links. Only people who manage links can create groups." });
        }
        if (form.Who == "roles" && (form.Roles ?? []).FirstOrDefault(r => context.RequestServices.GetRequiredService<Roles>().Find(r) is null) is { } missing)
        {
            return Results.BadRequest(new { error = $"The role {missing} no longer exists. Select another role." });
        }
        // Watching creates or changes a sensor, so it needs the sensor permission. Checked before anything is saved.
        var watch = mine ? null : form.Watch;
        if (mine && form.Watch is { On: true })
        {
            return Results.BadRequest(new { error = "A link only you see can't have a sensor. Sensors and their alerts are shared." });
        }
        if (watch is not null)
        {
            if (Access.RefuseUnless(context, Permissions.SensorsEdit) is { } cannot)
            {
                return cannot;
            }
            var was = id is null ? null : links.All().FirstOrDefault(l => l.Id == id)?.Sensor;
            if (watch.On && sensors.CanWatch(was, Links.Clean(form.Url)) is { } bad)
            {
                return Results.BadRequest(new { error = bad });
            }
        }
        var who = ActivityLog.Who(context);
        var (link, problem) = links.Save(id, form, who, DevTools.On(settings), mine ? v.Person : null);
        if (link is null)
        {
            return Results.BadRequest(new { error = problem });
        }
        // A link only its owner sees has no name or address in the log, which everyone with the log can read.
        log.Record(context, "links", id is null ? "link.add" : "link.change", mine ? (id is null ? "Added a link of their own to Links" : "Changed a link of their own on Links")
            : (id is null ? $"Added {link.Name} to Links" : $"Changed {link.Name} on Links") + (link.Roles is { Count: > 0 } r ? $", for {string.Join(", ", r.Select(x => context.RequestServices.GetRequiredService<Roles>().Find(x)?.Name ?? x))}" : ""));
        // A watched link made into your own loses its sensor, which was shared.
        if (mine && old?.Sensor is { } shared && sensors.Delete(shared) is { } dropped)
        {
            log.Record(context, "sensors", "sensor.delete", $"Deleted the sensor {dropped.Name}. Its link is now only one person's");
        }
        if (watch is { On: true })
        {
            var (sensor, failed) = sensors.Watch(link.Sensor, link.Name, link.Url, link.Group, watch.Type, who);
            if (sensor is null)
            {
                return Results.BadRequest(new { error = failed });
            }
            if (sensor != link.Sensor)
            {
                log.Record(context, "sensors", "sensor.add", $"Added the sensor {link.Name} to watch the link");
            }
            link = links.SetSensor(link.Id, sensor) ?? link;
        }
        else if (watch is { On: false } && link.Sensor is { } watcher)
        {
            if (sensors.Delete(watcher) is { } gone)
            {
                log.Record(context, "sensors", "sensor.delete", $"Deleted the sensor {gone.Name}. The alerts of its link are off");
            }
            link = links.SetSensor(link.Id, null) ?? link;
        }
        return Results.Ok(link);
    }
}

/// <summary>Watch links: which to watch, which to stop watching, and the alert type for new ones (null = default).</summary>
public sealed record WatchManyForm(List<string>? Watch, List<string>? Unwatch, string? Type = null);
