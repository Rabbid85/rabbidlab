using Microsoft.AspNetCore.DataProtection;

namespace RabbidLab.Server;

/// <summary>every computer with our client, in clients.json</summary>
public sealed partial class Clients(DataFolder folder, TimeProvider clock, IDataProtectionProvider protection)
{
    /// <summary>check-ins are 5 minutes apart, the open request for orders keeps it online in between</summary>
    public static readonly TimeSpan Online = TimeSpan.FromMinutes(3);

    /// <summary>so a flood of joins can't fill the list</summary>
    public const int MaxWaiting = 200;
    public const int MaxClients = 2000;

    /// <summary>longest OS, version or user name we take from a client</summary>
    public const int MaxText = 128;

    // every check-in changes the time, not worth a write each
    private static readonly TimeSpan SaveEvery = TimeSpan.FromMinutes(2);

    private readonly IDataProtector protector = protection.CreateProtector("RabbidLab.Clients.UninstallCode");
    private readonly JsonFile<ClientsFile> file = folder.Json<ClientsFile>("clients.json", JsonStyle.Indented);
    private DateTime lastSave;
    private bool hasUnsavedTimes;

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public IReadOnlyList<Client> All()
    {
        lock (file.Gate)
        {
            return ByName(file.Read().Clients);
        }
    }

    public Client? Find(string id)
    {
        lock (file.Gate)
        {
            return file.Read().Clients.FirstOrDefault(c => c.Id == id);
        }
    }

    /// <summary>the approved computers somebody is signed in to</summary>
    public List<Client> SignedIn(string username) =>
    [
        .. All().Where(client => client.Approved is not null
            && client.User is { } user
            && string.Equals(user[(user.LastIndexOf('\\') + 1)..], username, StringComparison.OrdinalIgnoreCase)),
    ];

    /// <summary>new computers wait for approval</summary>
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
            var saved = file.Read();
            saved.Approve = approve;
            Save(saved);
        }
    }

    public Client? Approve(string id, string by) => Change(id, client =>
    {
        client.Approved ??= Now;
        client.ApprovedBy ??= by;
        client.Rejected = null;
        client.RejectedBy = null;
    });

    /// <summary>only one that's still waiting, null when it isn't</summary>
    public Client? Reject(string id, string by) => Change(
        id,
        client =>
        {
            client.Rejected = Now;
            client.RejectedBy = by;
        },
        client => client is { Approved: null, Rejected: null });

    /// <summary>a rejected one goes back to waiting</summary>
    public Client? Allow(string id) => Change(
        id,
        client =>
        {
            client.Rejected = null;
            client.RejectedBy = null;
        },
        client => client.Rejected is not null);

    /// <summary>no group means back to the one it gets by itself</summary>
    public Client? SetGroup(string id, string? group, string by, string? why) => Change(id, client =>
    {
        var isPicked = group is not null;
        client.Group = group;
        client.GroupBy = isPicked ? by : null;
        client.GroupAt = isPicked ? Now : null;
        client.GroupWhy = isPicked ? why : null;
    });

    /// <summary>its secret stops working, so it has to join again</summary>
    public Client? Remove(string id)
    {
        lock (file.Gate)
        {
            return RemoveFrom(file.Read().Clients, id);
        }
    }

    public bool IsOnline(Client client) => client.Stopped is null && Now - client.LastSeen < Online;

    /// <summary>it's still asking for orders. Only keeps it online, coming back is up to the check-in</summary>
    public void Seen(string id)
    {
        lock (file.Gate)
        {
            if (Find(id) is { } client && IsOnline(client))
            {
                client.LastSeen = Now;
            }
        }
    }

    /// <summary>writes the times we were still sitting on, for when the server stops</summary>
    public void Flush()
    {
        lock (file.Gate)
        {
            if (hasUnsavedTimes)
            {
                Save(file.Read());
            }
        }
    }

    // null when it isn't there or onlyIf says no
    private Client? Change(string id, Action<Client> change, Func<Client, bool>? onlyIf = null)
    {
        lock (file.Gate)
        {
            if (Find(id) is not { } client || onlyIf?.Invoke(client) == false)
            {
                return null;
            }

            change(client);
            Save(file.Read());
            return client;
        }
    }

    private Client? RemoveFrom(List<Client> clients, string id)
    {
        var client = clients.Find(c => c.Id == id);
        if (client is null)
        {
            return null;
        }

        clients.Remove(client);
        Save(file.Read());
        return client;
    }

    private void Save(ClientsFile saved)
    {
        file.Save(saved);
        lastSave = Now;
        hasUnsavedTimes = false;
    }

    private static List<Client> ByName(IEnumerable<Client> clients) =>
        [.. clients.OrderBy(c => c.Computer, StringComparer.OrdinalIgnoreCase)];

    private static bool HasName(Client client, string name) =>
        string.Equals(client.Computer, name, StringComparison.OrdinalIgnoreCase);

    private static string? Cut(string? text) => text is { Length: > MaxText } ? text[..MaxText] : text;
}
