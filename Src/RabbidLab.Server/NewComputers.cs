using System.Security.Cryptography;

namespace RabbidLab.Server;

/// <summary>A computer started from the boot media, as it said it is. Nothing on it is changed while it waits.</summary>
public sealed record NewComputer(string Id, string Secret, string Serial, string? Maker, string? Model, string? Mac, long? Memory, string? Via, string? Address, DateTimeOffset Started)
{
    public DateTimeOffset Heard { get; set; }

    /// <summary>Its disks that Windows can go on. Null when its boot media is from before installing.</summary>
    public IReadOnlyList<HelloDisk>? Disks { get; init; }

    /// <summary>What it is approved for (Installs), and why the last try failed.</summary>
    public string? Install { get; set; }
    public string? Problem { get; set; }

    /// <summary>What it is, in words: its make and model.</summary>
    public string Kind => string.Join(' ', new[] { Maker, Model }.OfType<string>());
}

/// <summary>A disk in a new computer, by Windows' number for it.</summary>
public sealed record HelloDisk(int Number, string? Name, long Size);

/// <summary>What the imaging tool says about its computer.</summary>
public sealed record HelloForm(string? Serial, string? Maker, string? Model, string? Mac, long? Memory, string? Via, List<HelloDisk>? Disks = null);

public sealed record StillForm(string? Id, string? Secret);

/// <summary>Computers started from the boot media, waiting (Imaging, New computers). Kept in memory: each one asks every few seconds, and says hello again after this server restarts.</summary>
public sealed class NewComputers(TimeProvider clock)
{
    public const int Most = 200;
    public static readonly TimeSpan Quiet = TimeSpan.FromSeconds(45);
    public static readonly TimeSpan Forgotten = TimeSpan.FromHours(1);

    private readonly Lock gate = new();
    private readonly List<NewComputer> all = [];
    private readonly Dictionary<string, DateTimeOffset> removed = [];

    /// <summary>The ones heard from in the last hour, newest first.</summary>
    public IReadOnlyList<NewComputer> All()
    {
        lock (gate)
        {
            Sweep();
            return [.. all.OrderByDescending(c => c.Started)];
        }
    }

    public bool Here(NewComputer c) => clock.GetUtcNow() - c.Heard < Quiet;

    /// <summary>A computer started and connected. One that started before gets a new entry with a new secret, so nothing said about the old one passes to it. Null when the list is full.</summary>
    public NewComputer? Hello(HelloForm form, string? address)
    {
        var now = clock.GetUtcNow();
        var serial = Clean(form.Serial, 64) ?? "";
        var mac = Clean(form.Mac, 17);
        lock (gate)
        {
            Sweep();
            all.RemoveAll(c => c.Serial == serial && c.Mac == mac);
            if (all.Count >= Most)
            {
                return null;
            }
            var made = new NewComputer(Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant(), Convert.ToHexString(RandomNumberGenerator.GetBytes(32)), serial,
                Clean(form.Maker, 64), Clean(form.Model, 64), mac, form.Memory is > 0 and < 1L << 50 ? form.Memory : null,
                form.Via is "usb" or "iso" or "network" ? form.Via : null, address, now)
            {
                Heard = now, Disks = form.Disks?.Where(d => d.Number is >= 0 and < 1000 && d.Size > 0).Take(32).Select(d => d with { Name = Clean(d.Name, 64) }).ToList(),
            };
            all.Add(made);
            return made;
        }
    }

    /// <summary>The computer is still there. "waiting", "removed", or null when it isn't known and has to say hello again.</summary>
    public string? Still(StillForm form)
    {
        lock (gate)
        {
            Sweep();
            if (removed.ContainsKey(form.Id ?? ""))
            {
                return "removed";
            }
            var c = all.FirstOrDefault(x => x.Id == form.Id);
            if (c is null || !CryptographicOperations.FixedTimeEquals(System.Text.Encoding.UTF8.GetBytes(c.Secret), System.Text.Encoding.UTF8.GetBytes(form.Secret ?? "")))
            {
                return null;
            }
            c.Heard = clock.GetUtcNow();
            return "waiting";
        }
    }

    public NewComputer? Find(string? id)
    {
        lock (gate)
        {
            Sweep();
            return all.FirstOrDefault(x => x.Id == id);
        }
    }

    public NewComputer? Remove(string id)
    {
        lock (gate)
        {
            var c = all.FirstOrDefault(x => x.Id == id);
            if (c is not null)
            {
                all.Remove(c);
                removed[id] = clock.GetUtcNow();
            }
            return c;
        }
    }

    private void Sweep()
    {
        var now = clock.GetUtcNow();
        all.RemoveAll(c => now - c.Heard > Forgotten);
        foreach (var old in removed.Where(r => now - r.Value > TimeSpan.FromDays(1)).Select(r => r.Key).ToList())
        {
            removed.Remove(old);
        }
    }

    // What a computer says about itself is text from anyone: no control characters, and only so long.
    private static string? Clean(string? text, int most)
    {
        var s = new string([.. (text ?? "").Where(c => !char.IsControl(c))]).Trim();
        return s.Length == 0 ? null : s.Length > most ? s[..most] : s;
    }
}

/// <summary>How many times one address may say hello from boot media: 60 in ten minutes, enough for a room of computers behind one address.</summary>
public sealed class HelloLimiter(TimeProvider clock) : Limiter(60, clock, byAddress: true);
