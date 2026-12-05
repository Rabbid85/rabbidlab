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

    /// <summary>SHA-256 of the client's secret, which only the client has.</summary>
    public string SecretHash { get; set; } = "";

    /// <summary>Until when the client may be uninstalled on its computer; null or past means it's locked.</summary>
    public DateTime? RemovalUntil { get; set; }

    /// <summary>The client is to uninstall itself at its next check-in.</summary>
    public bool Uninstall { get; set; }

    /// <summary>
    /// The uninstall code, stored encrypted: typed on the computer, it unlocks uninstalling there without this server
    /// (UninstallCode). CodeCheck is what the computer is given to check it with, and CodeHeld whether it has said it
    /// holds that check, so the code works there.
    /// </summary>
    public string? Code { get; set; }
    public string? CodeCheck { get; set; }
    public bool CodeHeld { get; set; }

    /// <summary>When the client last said the code was typed on its computer, so one use is logged once.</summary>
    public DateTime? CodeUsed { get; set; }

    /// <summary>When the client said its service was stopping (a restart, an update, an uninstall); null once it checks in again.</summary>
    public DateTime? Stopped { get; set; }

    /// <summary>Errors its client ran into, newest first; the same one again counts up. Cleared from Devices.</summary>
    public List<ClientProblem>? Problems { get; set; }

    /// <summary>The tier it was put in by hand, with who, when and why; null while it has the tier it gets by itself (Tiers.cs).</summary>
    public int? Tier { get; set; }
    public string? TierBy { get; set; }
    public DateTime? TierAt { get; set; }
    public string? TierWhy { get; set; }

    /// <summary>
    /// Its network is blocked (NetBlocks.cs): since when, by whom and why; null while it is not. BlockSeen once its client
    /// has said the block is in place. UnblockAsked while an unblock waits for a computer that is out of contact.
    /// Unblocked is when it was last unblocked, so a block its client reports from before then is not taken up again.
    /// </summary>
    public DateTime? Blocked { get; set; }
    public string? BlockedBy { get; set; }
    public string? BlockedWhy { get; set; }
    public bool BlockSeen { get; set; }
    public DateTime? UnblockAsked { get; set; }
    public DateTime? Unblocked { get; set; }

    /// <summary>A domain controller, as its client says: blocking its network is warned about.</summary>
    public bool Dc { get; set; }
}

/// <summary>An error a client ran into: where (update, windows-update, inventory, connection, orders, client), what, when first and last, how often.</summary>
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

    /// <summary>Whether computers that join wait for an admin before they count as devices.</summary>
    public bool Approve { get; set; } = true;

    /// <summary>
    /// After how many days without this server a client's uninstall lock lets go by itself, so computers aren't stuck
    /// when the server is gone for good. 0 for never.
    /// </summary>
    public int UnlockAfterDays { get; set; } = 30;
}

/// <summary>
/// The computers with the Rabbid Lab client, kept in clients.json in the data folder. A client joins with just the
/// server's address and gets its own id and secret, which it checks in with from then on. New ones wait to be let in.
/// </summary>
public sealed class Clients(DataFolder folder, TimeProvider clock, IDataProtectionProvider protection)
{
    /// <summary>The days without the server after which the uninstall lock lets go, while that's turned on.</summary>
    public const int OfflineDays = 30;

    private readonly IDataProtector protector = protection.CreateProtector("RabbidLab.Clients.UninstallCode");

    /// <summary>How long after it was last seen a client still counts as online: it checks in every 5 minutes, and its open request for orders keeps it seen in between (Seen).</summary>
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

    /// <summary>After how many days without this server a client's uninstall lock lets go; 0 for never.</summary>
    public int UnlockAfterDays
    {
        get
        {
            lock (file.Gate)
            {
                return file.Read().UnlockAfterDays;
            }
        }
    }

    public void SetUnlockAfter(int days)
    {
        lock (file.Gate)
        {
            var f = file.Read();
            f.UnlockAfterDays = Math.Clamp(days, 0, 3650);
            Save(f);
        }
    }

    /// <summary>
    /// The computer's uninstall code, for an admin to read out, and whether the computer holds the check for it. A code
    /// that can't be read here any more (the keys it was encrypted with are gone) is replaced, and the computer gets the
    /// new one's check at its next check-in. Null when the client isn't here.
    /// </summary>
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

    // --- The recovery file (Recovery.cs) -------------------------------------------------------------------------------

    /// <summary>Every computer as a recovery file keeps it: what its client proves itself with, and its uninstall code as it is typed.</summary>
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
                    Code = code, CodeCheck = code is null ? null : c.CodeCheck, Tier = c.Tier, TierBy = c.TierBy, TierAt = c.TierAt, TierWhy = c.TierWhy,
                };
            })];
        }
    }

    /// <summary>
    /// Puts back the computers of a recovery file that are not here: each as it was, offline until its client checks in,
    /// its code encrypted to this server. One already here (by its id) is left as it is. How many were added and how many
    /// were here.
    /// </summary>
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
                    Tier = r.Tier, TierBy = r.TierBy, TierAt = r.TierAt, TierWhy = r.TierWhy,
                });
                added++;
            }
            if (added > 0)
            {
                Save(f);
            }
            return (added, here);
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

    /// <summary>A computer joining: its id and secret, or why the list has no room for it. self: this server's own client, approved straight away.</summary>
    public (Client? Client, string? Secret, string? Problem) Join(string computer, string? os, string? version, string? address, bool self = false)
    {
        lock (file.Gate)
        {
            var f = file.Read();
            // The same computer joining again while it waits (it lost its secret, say) replaces its old entry.
            f.Clients.RemoveAll(c => c.Approved is null && string.Equals(c.Computer, computer, StringComparison.OrdinalIgnoreCase) && c.Address == address);
            if (f.Approve && f.Clients.Count(c => c.Approved is null) >= MaxWaiting)
            {
                return (null, null, $"{MaxWaiting} computers are already pending approval. Approve or remove some first.");
            }
            if (f.Clients.Count >= MaxClients)
            {
                return (null, null, $"Devices is at its limit of {MaxClients} computers. Remove some first.");
            }
            var secret = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
            var now = clock.GetUtcNow().UtcDateTime;
            var client = new Client
            {
                Id = Convert.ToHexString(RandomNumberGenerator.GetBytes(12)).ToLowerInvariant(),
                Computer = computer,
                Os = Cut(os),
                Version = Cut(version),
                Address = address,
                Joined = now,
                LastSeen = now,
                Approved = f.Approve && !self ? null : now,
                ApprovedBy = self ? "this server" : f.Approve ? null : "automatic approval",
                SecretHash = Hash(secret),
            };
            NewCode(client);
            f.Clients.Add(client);
            Save(f);
            return (client, secret, null);
        }
    }

    /// <summary>
    /// A check-in: what the client says now. Null when the id or secret is wrong, or the client was removed. codeHash is
    /// the hash in the uninstall code's check the computer holds, and codeUsed when the code was last typed there:
    /// usedNow says that's news, to be logged once.
    /// </summary>
    public Client? CheckIn(string id, string secret, string? computer, string? os, string? version, string? user, string? address,
        string? codeHash, DateTime? codeUsed, out bool usedNow)
    {
        usedNow = false;
        lock (file.Gate)
        {
            var f = file.Read();
            if (Known(f, id, secret) is not { } c)
            {
                return null;
            }
            var before = (c.Computer, c.Os, c.Version, c.User, c.Address, c.CodeCheck, c.CodeHeld, c.CodeUsed, c.Stopped);
            c.Stopped = null;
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

    /// <summary>The client's service is stopping: it counts as offline from now, until it checks in again. False when the id or secret is wrong.</summary>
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
            Save(f);
            return c;
        }
    }

    /// <summary>Puts a computer in a tier by hand, or with null back in the tier it gets by itself.</summary>
    // --- The network block (NetBlocks.cs) ---------------------------------------------------------------------------------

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

    /// <summary>
    /// What a check-in says of the computer's block, against what is kept: one of the Net words when something came of
    /// it, or null. opened: it was unblocked at the computer (code or admin). since: when its client says it was blocked.
    /// </summary>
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

    public Client? SetTier(string id, int? tier, string by, string? why)
    {
        lock (file.Gate)
        {
            var f = file.Read();
            if (f.Clients.FirstOrDefault(x => x.Id == id) is not { } c)
            {
                return null;
            }
            (c.Tier, c.TierBy, c.TierAt, c.TierWhy) = (tier, tier is null ? null : by, tier is null ? null : clock.GetUtcNow().UtcDateTime, tier is null ? null : why);
            Save(f);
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

    /// <summary>
    /// Allows the client to be uninstalled on its computer for the next hour, or locks it again. With now, the client
    /// is also told to uninstall itself at its next check-in. A client is locked unless this says otherwise.
    /// </summary>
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
            // The order is the allowance: the client allows itself the few minutes the uninstall takes. The hour that came
            // with the order ends here, so a client that's installed again afterwards is locked from the start.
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

    /// <summary>
    /// Its client's request for orders is open (api/clients/next, asked again within a minute): it counts as seen, so it
    /// shows online between its check-ins every 5 minutes, as Datto's agents do over the connection they keep open. Kept in
    /// memory and written with the next save. Only a client that's online stays so: coming back is its check-in's to say,
    /// which starts what waits for it coming online (Workflows.CameOnline).
    /// </summary>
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
