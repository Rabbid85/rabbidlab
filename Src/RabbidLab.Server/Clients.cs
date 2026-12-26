using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using RabbidLab.Client;

namespace RabbidLab.Server;

/// <summary>A computer with the Rabbid Lab client: what it said at its last check-in, and whether an admin let it in.</summary>
public sealed class Client
{
    public string Id { get; set; } = "";
    public string Computer { get; set; } = "";
    public string? Os { get; set; }
    public string? Version { get; set; }

    /// <summary>Who is signed in to Windows on it, as DOMAIN\name, or null for nobody.</summary>
    public string? User { get; set; }
    public string? Address { get; set; }
    public DateTime Joined { get; set; }
    public DateTime LastSeen { get; set; }

    /// <summary>Who let it in, and when; null while it waits for an admin.</summary>
    public string? ApprovedBy { get; set; }
    public DateTime? Approved { get; set; }

    /// <summary>It joined and has not checked in since.</summary>
    public bool Fresh { get; set; }

    /// <summary>SHA-256 of the client's secret, which only the client has.</summary>
    public string SecretHash { get; set; } = "";

    /// <summary>Until when the client may be uninstalled on its computer; null or past means it's locked.</summary>
    public DateTime? RemovalUntil { get; set; }

    /// <summary>The client is to uninstall itself at its next check-in.</summary>
    public bool Uninstall { get; set; }

    /// <summary>The uninstall code, stored encrypted. Typed on the computer it unlocks uninstall without this server (UninstallCode). CodeCheck is the check value the computer gets; CodeHeld is whether it confirmed holding it.</summary>
    public string? Code { get; set; }
    public string? CodeCheck { get; set; }
    public bool CodeHeld { get; set; }

    /// <summary>When the client last said the code was typed on its computer, so one use is logged once.</summary>
    public DateTime? CodeUsed { get; set; }

    /// <summary>When the client said its service was stopping (restart, update, uninstall). Null once it checks in again.</summary>
    public DateTime? Stopped { get; set; }

    /// <summary>Errors its client ran into, newest first; the same one again counts up. Cleared from Devices.</summary>
    public List<ClientProblem>? Problems { get; set; }

    /// <summary>The client version it went back from after an update, or null.</summary>
    public string? WentBack { get; set; }

    /// <summary>The group someone put it in, with who, when and why. Null while it is in the group it gets by itself (DeviceGroups.cs).</summary>
    public string? Group { get; set; }
    public string? GroupBy { get; set; }
    public DateTime? GroupAt { get; set; }
    public string? GroupWhy { get; set; }

    /// <summary>From before groups: the tier someone had put it in. Read once, when tiers become groups (Clients.TiersToGroups).</summary>
    public int? Tier { get; set; }
    public string? TierBy { get; set; }
    public DateTime? TierAt { get; set; }
    public string? TierWhy { get; set; }

    /// <summary>Network block (NetBlocks.cs): since when, by whom and why; null if not blocked. BlockSeen: the client confirmed it. UnblockAsked: an unblock is waiting for an offline computer. Unblocked: last unblock time, so an older block the client reports isn't taken up again.</summary>
    public DateTime? Blocked { get; set; }
    public string? BlockedBy { get; set; }
    public string? BlockedWhy { get; set; }
    public bool BlockSeen { get; set; }
    public DateTime? UnblockAsked { get; set; }
    public DateTime? Unblocked { get; set; }

    /// <summary>A domain controller, as its client says: it goes in Domain controllers by itself, and blocking its network is warned about.</summary>
    public bool Dc { get; set; }

    /// <summary>A laptop or a tablet, as its client says: it goes in Laptops by itself.</summary>
    public bool Laptop { get; set; }

    /// <summary>Rejected while it waited to be let in: when and by whom. It stays listed, so the same computer can't ask again unseen. Null once it is allowed again.</summary>
    public DateTime? Rejected { get; set; }
    public string? RejectedBy { get; set; }

    /// <summary>Decommissioned: when and by whom, and when its client was told to uninstall (null while it has not checked in since). Kept in ClientsFile.Gone with everything known about it.</summary>
    public DateTime? Decommissioned { get; set; }
    public string? DecommissionedBy { get; set; }
    public DateTime? Left { get; set; }
}

/// <summary>A client error: where (update, windows-update, inventory, connection, orders, client), what, first and last seen, count.</summary>
public sealed class ClientProblem
{
    public string Area { get; set; } = "";
    public string Message { get; set; } = "";
    public DateTime First { get; set; }
    public DateTime At { get; set; }
    public int Count { get; set; }
}

public sealed record ProblemForm(string? Area, string? Message, string? At, int Count);

public sealed class ClientsFile
{
    public List<Client> Clients { get; set; } = [];

    /// <summary>Decommissioned computers: out of every list but Decommissioned, with their history kept. One comes back by Recommission, or by its client being installed again.</summary>
    public List<Client> Gone { get; set; } = [];

    /// <summary>Whether computers that join wait for an admin before they count as devices.</summary>
    public bool Approve { get; set; } = true;

    /// <summary>The longest any group's device policy keeps the uninstall lock on a computer that cannot reach this server, in days; 0 = never released. The installer's Remove page reads it here (ClientPlan.cs)
    /// to say what removing this server means for the clients left behind. Before device policies it was the setting itself, and the starting policies are made from it (DevicePolicies.FromSettings).</summary>
    public int UnlockAfterDays { get; set; } = 30;
}

/// <summary>Computers with the client, in clients.json. A client joins with just the server address and gets an id and secret to check in with. New ones wait for approval.</summary>
public sealed class Clients(DataFolder folder, TimeProvider clock, IDataProtectionProvider protection)
{
    private readonly IDataProtector protector = protection.CreateProtector("RabbidLab.Clients.UninstallCode");

    /// <summary>How long after last seen a client still counts as online. It checks in every 5 minutes, and its open orders request keeps it seen in between (Seen).</summary>
    public static readonly TimeSpan Online = TimeSpan.FromMinutes(3);

    /// <summary>How many computers may wait to be let in at once, so a flood of joins can't fill the list.</summary>
    public const int MaxWaiting = 200;

    /// <summary>How many computers the list holds in all.</summary>
    public const int MaxClients = 2000;

    /// <summary>The longest text a client may send for its operating system, version or user.</summary>
    public const int MaxText = 128;

    // A check-in that changes nothing but its time is written this often at most.
    private static readonly TimeSpan SaveEvery = TimeSpan.FromMinutes(2);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private readonly JsonFile<ClientsFile> file = folder.Json<ClientsFile>("clients.json", Json);
    private DateTimeOffset written;
    private bool changed;

    public IReadOnlyList<Client> All()
    {
        lock (file.Gate)
        {
            return [.. file.Read().Clients.OrderBy(c => c.Computer, StringComparer.OrdinalIgnoreCase)];
        }
    }

    /// <summary>Whether new computers wait to be let in.</summary>
    public bool Waits
    {
        get
        {
            lock (file.Gate)
            {
                return file.Read().Approve;
            }
        }
    }

    public void SetApprove(bool approve)
    {
        lock (file.Gate)
        {
            var f = file.Read();
            f.Approve = approve;
            Save(f);
        }
    }

    /// <summary>The longest the uninstall lock holds without this server, as the device policies in use have it; 0 for never. Kept in this file for the installer (ClientsFile.UnlockAfterDays).</summary>
    public int UnlockAfterDays
    {
        get
        {
            lock (file.Gate)
            {
                return file.Read().UnlockAfterDays;
            }
        }
        set
        {
            lock (file.Gate)
            {
                var f = file.Read();
                if (f.UnlockAfterDays != value)
                {
                    f.UnlockAfterDays = value;
                    Save(f);
                }
            }
        }
    }

    /// <summary>The computer's uninstall code for an admin to read out, and whether the computer holds its check value. A code that can no longer be decrypted (keys gone) is replaced, and the computer gets the new check at its next check-in. Null if the client isn't here.</summary>
    public (Client Client, string Code)? Reveal(string id)
    {
        lock (file.Gate)
        {
            var f = file.Read();
            var c = f.Clients.FirstOrDefault(x => x.Id == id);
            if (c is null)
            {
                return null;
            }
            string? code = null;
            try
            {
                code = c.Code is null || c.CodeCheck is null ? null : protector.Unprotect(c.Code);
            }
            catch (CryptographicException)
            {
                // Made again below.
            }
            if (code is null)
            {
                code = NewCode(c);
                Save(f);
            }
            return (c, UninstallCode.Show(code));
        }
    }

    // --- The recovery file (Recovery.cs) ---

    /// <summary>Every computer as the recovery file stores it: what its client authenticates with, and its uninstall code in clear.</summary>
    public List<RecoveryComputer> ForRecovery()
    {
        lock (file.Gate)
        {
            return [.. file.Read().Clients.Select(c =>
            {
                string? code = null;
                try
                {
                    code = c.Code is null ? null : protector.Unprotect(c.Code);
                }
                catch (CryptographicException)
                {
                    // Encrypted with keys that are gone: the file has no code for it.
                }
                return new RecoveryComputer
                {
                    Id = c.Id, Computer = c.Computer, Os = c.Os, SecretHash = c.SecretHash, Joined = c.Joined, Approved = c.Approved, ApprovedBy = c.ApprovedBy,
                    Code = code, CodeCheck = code is null ? null : c.CodeCheck, Group = c.Group, GroupBy = c.GroupBy, GroupAt = c.GroupAt, GroupWhy = c.GroupWhy,
                };
            })];
        }
    }

    /// <summary>Restores computers from a recovery file that aren't here: as they were, offline until they check in, code encrypted to this server. Existing ids are left alone. Returns added and already-here counts.</summary>
    public (int Added, int Here) Restore(IReadOnlyList<RecoveryComputer> computers)
    {
        lock (file.Gate)
        {
            var f = file.Read();
            var (added, here) = (0, 0);
            foreach (var r in computers.Where(r => r.Id.Length > 0 && r.SecretHash.Length > 0))
            {
                if (f.Clients.Any(c => c.Id == r.Id))
                {
                    here++;
                    continue;
                }
                f.Clients.Add(new Client
                {
                    Id = r.Id, Computer = r.Computer, Os = r.Os, SecretHash = r.SecretHash, Joined = r.Joined, LastSeen = r.Joined, Approved = r.Approved, ApprovedBy = r.ApprovedBy,
                    Stopped = clock.GetUtcNow().UtcDateTime, // offline here until its client checks in
                    Code = r.Code is null ? null : protector.Protect(r.Code), CodeCheck = r.Code is null ? null : r.CodeCheck, CodeHeld = r.Code is not null && r.CodeCheck is not null,
                    Group = r.Group, GroupBy = r.GroupBy, GroupAt = r.GroupAt, GroupWhy = r.GroupWhy,
                    Tier = r.Tier, TierBy = r.TierBy, TierAt = r.TierAt, TierWhy = r.TierWhy, // a file from before groups: turned into a group below
                });
                added++;
            }
            if (added > 0)
            {
                Save(f);
                TiersToGroups();
            }
            return (added, here);
        }
    }

    /// <summary>Tiers became groups: every computer someone had put in a tier goes, by hand, to the group that tier became, with who and why. Tier 0 is Servers, tier 2 is Workstations and tier 1 a group of its own.
    /// Returns whether any computer is in tier 1's group, so it is made.</summary>
    public bool TiersToGroups()
    {
        lock (file.Gate)
        {
            var f = file.Read();
            var moved = false;
            foreach (var c in f.Clients.Concat(f.Gone).Where(c => c.Tier is not null))
            {
                // The tier it had by itself: 0 for a Windows Server, 2 for everything else.
                var auto = c.Os?.Contains("Server", StringComparison.OrdinalIgnoreCase) == true ? 0 : 2;
                var to = c.Tier is < 0 or > 2 || (c.Tier == auto && c.TierWhy is null) ? null : c.Tier == auto ? DeviceGroups.Auto(c) : c.Tier switch { 0 => DeviceGroups.Servers, 1 => DeviceGroups.WasTierOne, _ => DeviceGroups.Workstations };
                (c.Group, c.GroupBy, c.GroupAt, c.GroupWhy) = (to, to is null ? null : c.TierBy, to is null ? null : c.TierAt, to is null ? null : c.TierWhy);
                (c.Tier, c.TierBy, c.TierAt, c.TierWhy) = (null, null, null, null);
                moved = true;
            }
            if (moved)
            {
                Save(f);
            }
            return f.Clients.Concat(f.Gone).Any(c => c.Group == DeviceGroups.WasTierOne);
        }
    }

    /// <summary>What a computer says it is at check-in: a domain controller, a laptop. Each decides the group it gets by itself.</summary>
    public void Is(string id, bool dc, bool laptop)
    {
        lock (file.Gate)
        {
            var f = file.Read();
            if (f.Clients.FirstOrDefault(x => x.Id == id) is { } c && (c.Dc != dc || c.Laptop != laptop))
            {
                (c.Dc, c.Laptop) = (dc, laptop);
                Save(f);
            }
        }
    }

    // A new uninstall code for the client, which its computer doesn't hold the check for yet.
    private string NewCode(Client c)
    {
        var code = UninstallCode.New();
        c.Code = protector.Protect(code);
        c.CodeCheck = UninstallCode.Check(code);
        c.CodeHeld = false;
        return code;
    }

    // Who approved a computer that nobody approved by hand.
    private const string ByServer = "this server", ByRule = "automatic approval";

    /// <summary>A computer joining: returns its id and secret, or why there is no room. self: this server's own client, approved at once. Again: it joined before and nothing about it is news.</summary>
    public (Client? Client, string? Secret, string? Problem, bool Again) Join(string computer, string? os, string? version, string? address, bool self = false)
    {
        lock (file.Gate)
        {
            var f = file.Read();
            // A rejected computer stays rejected under its name: a new join does not put it back among the ones waiting.
            if (!self && f.Clients.Any(c => c.Rejected is not null && string.Equals(c.Computer, computer, StringComparison.OrdinalIgnoreCase)))
            {
                return (null, null, RejectedText, false);
            }
            // The same computer joining again while it waits, or before it ever checked in (it lost its secret, say), keeps its entry and gets a new secret.
            bool Same(Client c) => string.Equals(c.Computer, computer, StringComparison.OrdinalIgnoreCase)
                && (c.Approved is null ? c.Address == address : c.Fresh && c.Group is null && c.Blocked is null && c.ApprovedBy is ByServer or ByRule);
            var old = f.Clients.Find(Same);
            f.Clients.RemoveAll(Same);
            if (f.Approve && f.Clients.Count(c => c.Approved is null && c.Rejected is null) >= MaxWaiting)
            {
                return (null, null, $"{MaxWaiting} computers are already pending approval. Approve or remove some first.", false);
            }
            if (f.Clients.Count >= MaxClients)
            {
                return (null, null, $"Devices is at its limit of {MaxClients} computers. Remove some first.", false);
            }
            var secret = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
            var now = clock.GetUtcNow().UtcDateTime;
            // A decommissioned computer whose client is installed again comes back as itself, with what was kept about it, and waits to be let in like any other.
            var back = f.Gone.FirstOrDefault(c => string.Equals(c.Computer, computer, StringComparison.OrdinalIgnoreCase));
            var client = back ?? old ?? new Client { Id = Convert.ToHexString(RandomNumberGenerator.GetBytes(12)).ToLowerInvariant(), Computer = computer, Joined = now };
            if (back is not null)
            {
                f.Gone.Remove(back);
                (back.Decommissioned, back.DecommissionedBy, back.Left, back.Uninstall, back.RemovalUntil, back.Stopped, back.User) = (null, null, null, false, null, null, null);
            }
            client.Os = Cut(os);
            client.Version = Cut(version);
            client.Address = address;
            client.LastSeen = now;
            var again = back is null && old is not null && (old.Approved is null) == (f.Approve && !self);
            client.Approved = f.Approve && !self ? null : now;
            client.ApprovedBy = self ? ByServer : f.Approve ? null : ByRule;
            client.Fresh = true;
            client.SecretHash = Hash(secret);
            NewCode(client);
            f.Clients.Add(client);
            Save(f);
            return (client, secret, null, again);
        }
    }

    /// <summary>The client of a Windows that Rabbid Lab just installed: approved by whoever approved the install. A computer that was here keeps its entry, its group and what is kept about it, and gets a new secret, so the old Windows' client is no one any more. Null when Devices is full.</summary>
    public (Client Client, string Secret)? JoinInstalled(string? id, string computer, string? os, string? version, string? address, string by)
    {
        lock (file.Gate)
        {
            var f = file.Read();
            var client = f.Clients.FirstOrDefault(c => c.Id == id);
            var now = clock.GetUtcNow().UtcDateTime;
            if (client is null)
            {
                if (f.Clients.Count >= MaxClients)
                {
                    return null;
                }
                client = new Client { Id = Convert.ToHexString(RandomNumberGenerator.GetBytes(12)).ToLowerInvariant(), Joined = now };
                f.Clients.Add(client);
            }
            var secret = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
            (client.Computer, client.Os, client.Version, client.Address, client.LastSeen, client.Fresh, client.SecretHash) = (computer, Cut(os), Cut(version), address, now, true, Hash(secret));
            (client.Approved, client.ApprovedBy) = (client.Approved ?? now, client.ApprovedBy ?? by);
            // What was true of the Windows that is gone.
            (client.User, client.Stopped, client.Problems, client.WentBack, client.RemovalUntil, client.CodeUsed) = (null, null, null, null, null, null);
            NewCode(client);
            Save(f);
            return (client, secret);
        }
    }

    /// <summary>A check-in with what the client reports now. Null if the id or secret is wrong or the client was removed. codeHash: hash in the code check the computer holds. codeUsed: when the code was last typed there; usedNow is true when that is new, to log once. renamed: the name it had, when it reports a new one, and whether another computer here has the new name.</summary>
    public Client? CheckIn(string id, string secret, string? computer, string? os, string? version, string? user, string? address,
        string? codeHash, DateTime? codeUsed, out bool usedNow, out (string From, bool Taken)? renamed)
    {
        usedNow = false;
        renamed = null;
        lock (file.Gate)
        {
            var f = file.Read();
            if (Known(f, id, secret) is not { } c)
            {
                return null;
            }
            var before = (c.Computer, c.Os, c.Version, c.User, c.Address, c.CodeCheck, c.CodeHeld, c.CodeUsed, c.Stopped);
            (c.Stopped, c.Fresh) = (null, false);
            // A client from before uninstall codes gets one now.
            if (c.Code is null || c.CodeCheck is null)
            {
                NewCode(c);
            }
            c.CodeHeld = codeHash is { Length: > 0 } && c.CodeCheck!.EndsWith(":" + codeHash, StringComparison.OrdinalIgnoreCase);
            if (codeUsed is { } used && used <= clock.GetUtcNow().UtcDateTime.AddMinutes(5) && (c.CodeUsed is null || used > c.CodeUsed))
            {
                c.CodeUsed = used;
                usedNow = true;
            }
            c.Computer = string.IsNullOrWhiteSpace(computer) || computer.Trim().Length > 64 ? c.Computer : computer.Trim();
            // A computer may be renamed, but never quietly: a hacked one could take the name of another to be sent its work.
            if (!string.Equals(before.Computer, c.Computer, StringComparison.OrdinalIgnoreCase))
            {
                var name = c.Computer;
                renamed = (before.Computer, f.Clients.Any(o => o.Id != c.Id && string.Equals(o.Computer, name, StringComparison.OrdinalIgnoreCase)));
            }
            c.Os = Cut(os) ?? c.Os;
            c.Version = Cut(version) ?? c.Version;
            c.User = string.IsNullOrWhiteSpace(user) ? null : Cut(user.Trim());
            c.Address = address ?? c.Address;
            c.LastSeen = clock.GetUtcNow().UtcDateTime;
            changed = true;
            if (before != (c.Computer, c.Os, c.Version, c.User, c.Address, c.CodeCheck, c.CodeHeld, c.CodeUsed, c.Stopped) || clock.GetUtcNow() - written > SaveEvery)
            {
                Save(f);
            }
            return c;
        }
    }

    /// <summary>The version a computer went back from, as its client says at every check-in. True the first time it says it.</summary>
    public bool WentBack(string id, string? version)
    {
        lock (file.Gate)
        {
            var f = file.Read();
            var said = Cut(version);
            if (f.Clients.FirstOrDefault(x => x.Id == id) is not { } c || c.WentBack == said)
            {
                return false;
            }
            c.WentBack = said;
            Save(f);
            return said is not null;
        }
    }

    /// <summary>The client's service is stopping: offline from now until it checks in. False if the id or secret is wrong.</summary>
    public bool Stopping(string id, string secret)
    {
        lock (file.Gate)
        {
            var f = file.Read();
            if (Known(f, id, secret) is not { } c)
            {
                return false;
            }
            c.Stopped = clock.GetUtcNow().UtcDateTime;
            Save(f);
            return true;
        }
    }

    /// <summary>The client, when the id and secret are its own; nothing is changed.</summary>
    public Client? Verify(string id, string secret)
    {
        lock (file.Gate)
        {
            return Known(file.Read(), id, secret);
        }
    }

    public Client? Find(string id)
    {
        lock (file.Gate)
        {
            return file.Read().Clients.FirstOrDefault(x => x.Id == id);
        }
    }

    public Client? Approve(string id, string by)
    {
        lock (file.Gate)
        {
            var f = file.Read();
            var c = f.Clients.FirstOrDefault(x => x.Id == id);
            if (c is null)
            {
                return null;
            }
            c.Approved ??= clock.GetUtcNow().UtcDateTime;
            c.ApprovedBy ??= by;
            (c.Rejected, c.RejectedBy) = (null, null); // approving one that was rejected lets it in

            Save(f);
            return c;
        }
    }

    // --- The network block (NetBlocks.cs) ---

    public const string NetOpened = "opened";
    public const string NetAdopted = "adopted";
    public const string NetBlocked = "blocked";
    public const string NetUnblocked = "unblocked";

    private Client? Change(string id, Action<Client> change)
    {
        lock (file.Gate)
        {
            var f = file.Read();
            if (f.Clients.FirstOrDefault(x => x.Id == id) is not { } c)
            {
                return null;
            }
            change(c);
            Save(f);
            return c;
        }
    }

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    /// <summary>Blocked from here, or by its own client on a watched program: wanted from now, and not yet seen in place.</summary>
    public Client? Block(string id, string by, string? why, bool seen = false) =>
        Change(id, c => (c.Blocked, c.BlockedBy, c.BlockedWhy, c.BlockSeen, c.UnblockAsked) = (Now, by, string.IsNullOrWhiteSpace(why) ? null : why!.Trim(), seen, null));

    public Client? BlockSeen(string id) => Change(id, c => c.BlockSeen = c.Blocked is not null);

    /// <summary>Unblocked: nothing of the block is kept but when it ended.</summary>
    public Client? Unblock(string id) => Change(id, c => (c.Blocked, c.BlockedBy, c.BlockedWhy, c.BlockSeen, c.UnblockAsked, c.Unblocked) = (null, null, null, false, null, Now));

    /// <summary>An unblock for a computer that is out of contact: done when it is back.</summary>
    public Client? UnblockWaits(string id) => Change(id, c => c.UnblockAsked = c.Blocked is null ? null : Now);

    /// <summary>Compares what a check-in says about the block with what is stored. Returns a Net word if something changed, else null. opened: unblocked at the computer (code or admin). since: when the client says it was blocked.</summary>
    public string? Network(string id, bool blocked, DateTime? since, string? why, string? opened, bool dc)
    {
        lock (file.Gate)
        {
            var f = file.Read();
            if (f.Clients.FirstOrDefault(x => x.Id == id) is not { } c)
            {
                return null;
            }
            string? came = null;
            var was = c.Dc;
            c.Dc = dc;
            if (opened is "code" or "admin" or "offline" && c.Blocked is not null)
            {
                (c.Blocked, c.BlockedBy, c.BlockedWhy, c.BlockSeen, c.UnblockAsked, c.Unblocked) = (null, null, null, false, null, Now);
                came = NetOpened;
            }
            else if (c.Blocked is not null && c.UnblockAsked is not null && !blocked)
            {
                (c.Blocked, c.BlockedBy, c.BlockedWhy, c.BlockSeen, c.UnblockAsked, c.Unblocked) = (null, null, null, false, null, Now);
                came = NetUnblocked;
            }
            else if (c.Blocked is not null && c.UnblockAsked is null && blocked && !c.BlockSeen)
            {
                c.BlockSeen = true;
                came = NetBlocked;
            }
            else if (c.Blocked is null && blocked && since is { } at && (c.Unblocked is null || at > c.Unblocked))
            {
                // Its client blocked it by itself (a watched program was seen), since it was last unblocked from here.
                (c.Blocked, c.BlockedBy, c.BlockedWhy, c.BlockSeen) = (at > Now ? Now : at, "The client", string.IsNullOrWhiteSpace(why) ? null : why!.Trim() is var w && w.Length > NetBlocks.MostWhy ? w[..NetBlocks.MostWhy] : w, true);
                came = NetAdopted;
            }
            if (came is not null || was != dc)
            {
                Save(f);
            }
            return came;
        }
    }

    /// <summary>Puts a computer in a group by hand, or with null back in the group it gets by itself.</summary>
    public Client? SetGroup(string id, string? group, string by, string? why)
    {
        lock (file.Gate)
        {
            var f = file.Read();
            if (f.Clients.FirstOrDefault(x => x.Id == id) is not { } c)
            {
                return null;
            }
            (c.Group, c.GroupBy, c.GroupAt, c.GroupWhy) = (group, group is null ? null : by, group is null ? null : clock.GetUtcNow().UtcDateTime, group is null ? null : why);
            Save(f);
            return c;
        }
    }

    /// <summary>What a rejected computer's client is told when it asks to join again.</summary>
    public const string RejectedText = "This computer was rejected. An administrator can allow it again in Devices.";

    /// <summary>Rejects a computer that is waiting to be let in. It stays listed as rejected, and its client is told so at its next check-in. Null if it isn't waiting.</summary>
    public Client? Reject(string id, string by)
    {
        lock (file.Gate)
        {
            var f = file.Read();
            if (f.Clients.FirstOrDefault(x => x.Id == id) is not { Approved: null, Rejected: null } c)
            {
                return null;
            }
            (c.Rejected, c.RejectedBy) = (Now, by);
            Save(f);
            return c;
        }
    }

    /// <summary>A rejected computer waits to be let in again. Null if it wasn't rejected.</summary>
    public Client? Allow(string id)
    {
        lock (file.Gate)
        {
            var f = file.Read();
            if (f.Clients.FirstOrDefault(x => x.Id == id) is not { Rejected: not null } c)
            {
                return null;
            }
            (c.Rejected, c.RejectedBy) = (null, null);
            Save(f);
            return c;
        }
    }

    /// <summary>The decommissioned computers, by name.</summary>
    public IReadOnlyList<Client> Gone()
    {
        lock (file.Gate)
        {
            return [.. file.Read().Gone.OrderBy(c => c.Computer, StringComparer.OrdinalIgnoreCase)];
        }
    }

    /// <summary>A decommissioned computer by its id.</summary>
    public Client? FindGone(string id)
    {
        lock (file.Gate)
        {
            return file.Read().Gone.FirstOrDefault(x => x.Id == id);
        }
    }

    /// <summary>Decommissions an approved computer: it leaves every list but Decommissioned with what is kept about it, and its client is told to uninstall when it next checks in. Null if it isn't an approved computer.</summary>
    public Client? Decommission(string id, string by)
    {
        lock (file.Gate)
        {
            var f = file.Read();
            if (f.Clients.FirstOrDefault(x => x.Id == id) is not { Approved: not null } c)
            {
                return null;
            }
            f.Clients.Remove(c);
            (c.Decommissioned, c.DecommissionedBy, c.Left, c.Uninstall, c.RemovalUntil) = (Now, by, null, true, null);
            f.Gone.Add(c);
            Save(f);
            return c;
        }
    }

    /// <summary>Puts a decommissioned computer back as it was, while its client has not been told to uninstall yet. Null if it isn't decommissioned; told is true when its client was told already, and nothing changed.</summary>
    public Client? Recommission(string id, out bool told)
    {
        lock (file.Gate)
        {
            var f = file.Read();
            var c = f.Gone.FirstOrDefault(x => x.Id == id);
            told = c?.Left is not null;
            if (c is null || told)
            {
                return c;
            }
            f.Gone.Remove(c);
            (c.Decommissioned, c.DecommissionedBy, c.Uninstall) = (null, null, false);
            f.Clients.Add(c);
            Save(f);
            return c;
        }
    }

    /// <summary>A decommissioned computer's client checking in, by its id and secret: it is to uninstall. first is true the first time it is told. Null for anything else.</summary>
    public Client? Leaving(string id, string secret, out bool first)
    {
        first = false;
        lock (file.Gate)
        {
            var f = file.Read();
            var c = f.Gone.FirstOrDefault(x => x.Id == id);
            if (c is null || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(c.SecretHash), Encoding.UTF8.GetBytes(Hash(secret))))
            {
                return null;
            }
            first = c.Left is null;
            (c.Left, c.LastSeen) = (c.Left ?? Now, Now);
            Save(f);
            return c;
        }
    }

    /// <summary>Removes a decommissioned computer for good. What was kept about it is the caller's to delete.</summary>
    public Client? RemoveGone(string id)
    {
        lock (file.Gate)
        {
            var f = file.Read();
            var c = f.Gone.FirstOrDefault(x => x.Id == id);
            if (c is not null)
            {
                f.Gone.Remove(c);
                Save(f);
            }
            return c;
        }
    }

    /// <summary>Removes a client: its secret stops working, and it has to join again and wait for approval.</summary>
    public Client? Remove(string id)
    {
        lock (file.Gate)
        {
            var f = file.Read();
            var c = f.Clients.FirstOrDefault(x => x.Id == id);
            if (c is not null)
            {
                f.Clients.Remove(c);
                Save(f);
            }
            return c;
        }
    }

    /// <summary>How long an allowed uninstall stays allowed.</summary>
    public static readonly TimeSpan RemovalWindow = TimeSpan.FromHours(1);

    /// <summary>Allows the client to be uninstalled for the next hour, or locks it again. With now, the client is also told to uninstall itself at its next check-in. Locked by default.</summary>
    public Client? AllowRemoval(string id, bool allow, bool now = false)
    {
        lock (file.Gate)
        {
            var f = file.Read();
            var c = f.Clients.FirstOrDefault(x => x.Id == id);
            if (c is null)
            {
                return null;
            }
            c.RemovalUntil = allow ? clock.GetUtcNow().UtcDateTime + RemovalWindow : null;
            c.Uninstall = allow && now;
            Save(f);
            return c;
        }
    }

    /// <summary>Until when the client may be uninstalled, when that's still ahead.</summary>
    public DateTime? RemovalUntil(Client c) => c.RemovalUntil is { } until && until > clock.GetUtcNow().UtcDateTime ? until : null;

    /// <summary>Whether the client was ordered to uninstall itself. Said once: if it didn't work, it's ordered again.</summary>
    public bool TakeUninstall(string id)
    {
        lock (file.Gate)
        {
            var f = file.Read();
            var c = f.Clients.FirstOrDefault(x => x.Id == id);
            if (c is null || !c.Uninstall)
            {
                return false;
            }
            // The order is the allowance: the client allows itself the few minutes the uninstall takes. The hour ends here, so a reinstalled client starts locked.
            var allowed = RemovalUntil(c) is not null;
            c.Uninstall = false;
            c.RemovalUntil = null;
            Save(f);
            return allowed;
        }
    }

    /// <summary>At most this many errors kept for a computer, and taken from one check-in.</summary>
    public const int MostProblems = 50;
    public const int MostProblemsAtOnce = 20;
    public const int MostProblemText = 300;

    /// <summary>Errors the client sent with its check-in, added to the ones kept: the same one again counts up.</summary>
    public void AddProblems(string id, IEnumerable<ProblemForm> sent)
    {
        lock (file.Gate)
        {
            var f = file.Read();
            if (f.Clients.FirstOrDefault(x => x.Id == id) is not { } c)
            {
                return;
            }
            var now = clock.GetUtcNow().UtcDateTime;
            c.Problems ??= [];
            foreach (var p in sent.Take(MostProblemsAtOnce))
            {
                var message = p.Message?.Trim() is { Length: > 0 } m ? m[..Math.Min(m.Length, MostProblemText)] : null;
                if (message is null)
                {
                    continue;
                }
                var area = p.Area?.Trim() is { Length: > 0 } a ? a[..Math.Min(a.Length, 40)] : "client";
                // A time from the computer's clock, but never one ahead of this server's.
                var at = DateTime.TryParse(p.At, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out var t) && t.ToUniversalTime() < now ? t.ToUniversalTime() : now;
                var count = Math.Clamp(p.Count, 1, 100_000);
                if (c.Problems.FirstOrDefault(x => x.Area == area && x.Message == message) is { } same)
                {
                    same.Count = (int) Math.Min(int.MaxValue, (long) same.Count + count);
                    same.At = at > same.At ? at : same.At;
                }
                else
                {
                    c.Problems.Add(new ClientProblem { Area = area, Message = message, First = at, At = at, Count = count });
                }
            }
            c.Problems = [.. c.Problems.OrderByDescending(x => x.At).Take(MostProblems)];
            Save(f);
        }
    }

    /// <summary>The computer's errors were looked at: gone from the list. Null when it isn't here.</summary>
    public Client? ClearProblems(string id)
    {
        lock (file.Gate)
        {
            var f = file.Read();
            if (f.Clients.FirstOrDefault(x => x.Id == id) is not { } c)
            {
                return null;
            }
            c.Problems = null;
            Save(f);
            return c;
        }
    }

    /// <summary>Writes the check-in times still waiting to be written, such as when Rabbid Lab stops.</summary>
    public void Flush()
    {
        lock (file.Gate)
        {
            if (changed)
            {
                Save(file.Read());
            }
        }
    }

    public bool IsOnline(Client c) => c.Stopped is null && clock.GetUtcNow().UtcDateTime - c.LastSeen < Online;

    /// <summary>The client's orders request is open (api/clients/next): count it as seen so it shows online between 5-minute check-ins. Only keeps an online client online; coming back online is for the check-in.</summary>
    public void Seen(string id)
    {
        lock (file.Gate)
        {
            if (file.Read().Clients.FirstOrDefault(x => x.Id == id) is { } c && IsOnline(c))
            {
                c.LastSeen = clock.GetUtcNow().UtcDateTime;
            }
        }
    }

    /// <summary>The client with this id, when the secret is its own.</summary>
    private static Client? Known(ClientsFile f, string id, string secret) =>
        f.Clients.FirstOrDefault(x => x.Id == id) is { } c
        && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Hash(secret)), Encoding.ASCII.GetBytes(c.SecretHash)) ? c : null;

    private static string Hash(string secret) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));

    private static string? Cut(string? text) => text is { Length: > MaxText } ? text[..MaxText] : text;

    private void Save(ClientsFile f)
    {
        file.Save(f);
        written = clock.GetUtcNow();
        changed = false;
    }
}
