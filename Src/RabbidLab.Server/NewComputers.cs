using System.Security.Cryptography;

namespace RabbidLab.Server;

/// <summary>a computer started from the boot media, nothing on it changes while it waits</summary>
public sealed record NewComputer(
    string Id,
    string Secret,
    string Serial,
    string? Maker,
    string? Model,
    string? Mac,
    long? Memory,
    string? Via,
    string? Address,
    DateTimeOffset Started)
{
    public DateTimeOffset Heard { get; set; }

    /// <summary>where Windows can go, null when the boot media is too old to say</summary>
    public IReadOnlyList<HelloDisk>? Disks { get; init; }

    /// <summary>id of the install it's approved for</summary>
    public string? Install { get; set; }

    /// <summary>why the last try failed</summary>
    public string? Problem { get; set; }

    /// <summary>make and model</summary>
    public string Kind => string.Join(' ', new[] { Maker, Model }.OfType<string>());
}

/// <summary>Number is what Windows calls the disk</summary>
public sealed record HelloDisk(int Number, string? Name, long Size);

public sealed record HelloForm(
    string? Serial,
    string? Maker,
    string? Model,
    string? Mac,
    long? Memory,
    string? Via,
    List<HelloDisk>? Disks = null);

public sealed record StillForm(string? Id, string? Secret);

/// <summary>computers waiting to be approved. Only in memory, they say hello again after a restart</summary>
public sealed class NewComputers(TimeProvider clock)
{
    public const string Waiting = "waiting";
    private const string Removed = "removed";

    public const int Most = 200;
    private const int MostDisks = 32;
    private const int MostDiskNumber = 1000;
    private const int MaxText = 64;
    private const int MaxMac = 17;
    private const long MostMemory = 1L << 50;

    private static readonly TimeSpan Quiet = TimeSpan.FromSeconds(45);
    private static readonly TimeSpan Forgotten = TimeSpan.FromHours(1);
    private static readonly TimeSpan RemovedKept = TimeSpan.FromDays(1);

    private readonly Lock gate = new();
    private readonly List<NewComputer> computers = [];
    private readonly Dictionary<string, DateTimeOffset> removed = [];

    /// <summary>newest first</summary>
    public IReadOnlyList<NewComputer> All()
    {
        lock (gate)
        {
            Sweep();
            return [.. computers.OrderByDescending(c => c.Started)];
        }
    }

    public bool Here(NewComputer computer) => clock.GetUtcNow() - computer.Heard < Quiet;

    /// <summary>one that started before gets a new secret, the old one is done. Null when the list is full</summary>
    public NewComputer? Hello(HelloForm form, string? address)
    {
        var now = clock.GetUtcNow();
        var serial = PlainText.Line(form.Serial, MaxText) ?? "";
        var mac = PlainText.Line(form.Mac, MaxMac);
        lock (gate)
        {
            Sweep();
            computers.RemoveAll(c => c.Serial == serial && c.Mac == mac);
            if (computers.Count >= Most)
            {
                return null;
            }

            var computer = new NewComputer(
                Id: Ids.New(),
                Secret: Convert.ToHexString(RandomNumberGenerator.GetBytes(32)),
                Serial: serial,
                Maker: PlainText.Line(form.Maker, MaxText),
                Model: PlainText.Line(form.Model, MaxText),
                Mac: mac,
                Memory: form.Memory is > 0 and < MostMemory ? form.Memory : null,
                Via: form.Via is "usb" or "iso" or "network" ? form.Via : null,
                Address: address,
                Started: now)
            {
                Heard = now,
                Disks = form.Disks is null ? null : DisksIn(form.Disks),
            };
            computers.Add(computer);
            return computer;
        }
    }

    // anyone can send this, so whatever makes no sense is left out
    private static List<HelloDisk> DisksIn(List<HelloDisk> disks) =>
        [.. disks
            .Where(disk => disk is { Number: >= 0 and < MostDiskNumber, Size: > 0 })
            .Take(MostDisks)
            .Select(disk => disk with { Name = PlainText.Line(disk.Name, MaxText) })];

    /// <summary>waiting or removed, null when it has to say hello again</summary>
    public string? Still(StillForm form)
    {
        lock (gate)
        {
            Sweep();
            if (removed.ContainsKey(form.Id ?? ""))
            {
                return Removed;
            }

            var computer = computers.Find(c => c.Id == form.Id);
            if (computer is null || !SecretText.Same(computer.Secret, form.Secret ?? ""))
            {
                return null;
            }

            computer.Heard = clock.GetUtcNow();
            return Waiting;
        }
    }

    public NewComputer? Find(string? id)
    {
        lock (gate)
        {
            Sweep();
            return computers.Find(c => c.Id == id);
        }
    }

    public NewComputer? Remove(string id)
    {
        lock (gate)
        {
            if (computers.Find(c => c.Id == id) is not { } computer)
            {
                return null;
            }

            computers.Remove(computer);
            removed[id] = clock.GetUtcNow();
            return computer;
        }
    }

    private void Sweep()
    {
        var now = clock.GetUtcNow();
        computers.RemoveAll(c => now - c.Heard > Forgotten);
        foreach (var (id, at) in removed)
        {
            if (now - at > RemovedKept)
            {
                removed.Remove(id);
            }
        }
    }
}

/// <summary>60 hellos in ten minutes from one address, enough for a room full of computers behind it</summary>
public sealed class HelloLimiter(TimeProvider clock) : Limiter(60, clock, byAddress: true);
