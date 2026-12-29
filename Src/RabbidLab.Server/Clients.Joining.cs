using System.Security.Cryptography;
using System.Text;

namespace RabbidLab.Server;

/// <summary>a computer that wants in, as its client says</summary>
public sealed record JoiningComputer(string Name, string? Os, string? Version, string? Address);

// joining and checking in
public sealed partial class Clients
{
    /// <summary>what a rejected computer hears when it asks again</summary>
    public const string RejectedText = "This computer was rejected. An administrator can allow it again in Devices.";

    // approved without anyone clicking Approve
    private const string ByServer = "this server";
    private const string ByRule = "automatic approval";

    /// <summary>gives it an id and a secret, or says why not. This server's own client never waits</summary>
    public JoinResult Join(JoiningComputer joining, bool isThisServer = false)
    {
        lock (file.Gate)
        {
            var saved = file.Read();
            if (!isThisServer && saved.Clients.Any(c => c.Rejected is not null && HasName(c, joining.Name)))
            {
                return new JoinResult(null, null, RejectedText);
            }

            // lost its secret before it ever checked in, so it's the same one
            var earlier = saved.Clients.Where(c => IsSameJoin(c, joining)).ToList();
            if (WhyNoRoom(saved, earlier) is { } problem)
            {
                return new JoinResult(null, null, problem);
            }

            var old = earlier.FirstOrDefault();
            var gone = saved.Gone.Find(c => HasName(c, joining.Name));
            var isApproved = isThisServer || !saved.Approve;
            var isAgain = gone is null && old is not null && (old.Approved is not null) == isApproved;

            saved.Clients.RemoveAll(earlier.Contains);
            if (gone is not null)
            {
                saved.Gone.Remove(gone);
                BringBack(gone);
            }

            var client = gone ?? old ?? NewClient(joining.Name);
            saved.Clients.Add(client);
            client.Approved = isApproved ? Now : null;
            client.ApprovedBy = isApproved ? ByRule : null;
            if (isThisServer)
            {
                client.ApprovedBy = ByServer;
                client.Rejected = null;
                client.RejectedBy = null;
            }

            var secret = StartOver(client, joining);
            Save(saved);
            return new JoinResult(client, secret, Again: isAgain);
        }
    }

    /// <summary>first start of a Windows we installed. Keeps its entry but gets a new secret, null when the list is full</summary>
    public (Client Client, string Secret)? JoinInstalled(string? id, JoiningComputer joining, string by)
    {
        lock (file.Gate)
        {
            var saved = file.Read();
            var client = saved.Clients.Find(c => c.Id == id);
            if (client is null)
            {
                if (saved.Clients.Count >= MaxClients)
                {
                    return null;
                }

                client = NewClient(joining.Name);
                saved.Clients.Add(client);
            }

            client.Computer = joining.Name;
            client.Approved ??= Now;
            client.ApprovedBy ??= by;

            // that was the old Windows
            client.User = null;
            client.Stopped = null;
            client.Problems = null;
            client.WentBack = null;
            client.RemovalUntil = null;
            client.CodeUsed = null;

            var secret = StartOver(client, joining);
            Save(saved);
            return (client, secret);
        }
    }

    /// <summary>null when the secret is wrong or the computer was removed</summary>
    public CheckInResult? CheckIn(string id, string secret, CheckInForm form, string? address)
    {
        lock (file.Gate)
        {
            if (Verify(id, secret) is not { } client)
            {
                return null;
            }

            var before = Reported(client);
            var oldName = client.Computer;
            client.Stopped = null;
            client.Fresh = false;

            var codeUsed = CheckCode(client, form);
            TakeReport(client, form, address);
            client.LastSeen = Now;
            hasUnsavedTimes = true;
            if (!before.Equals(Reported(client)) || Now - lastSave > SaveEvery)
            {
                Save(file.Read());
            }

            // never quietly, a hacked computer could take another one's name to get its work
            if (HasName(client, oldName))
            {
                return new CheckInResult(client, codeUsed, null, false);
            }

            var isNameTaken = file.Read().Clients.Any(c => c.Id != client.Id && HasName(c, client.Computer));
            return new CheckInResult(client, codeUsed, oldName, isNameTaken);
        }
    }

    /// <summary>the client says it at every check-in, true only the first time</summary>
    public bool WentBack(string id, string? version)
    {
        var said = Cut(version);
        var changed = Change(id, client => client.WentBack = said, client => client.WentBack != said);
        return changed is not null && said is not null;
    }

    /// <summary>its service is stopping, so it's offline right away</summary>
    public bool Stopping(string id, string secret)
    {
        lock (file.Gate)
        {
            if (Verify(id, secret) is not { } client)
            {
                return false;
            }

            client.Stopped = Now;
            Save(file.Read());
            return true;
        }
    }

    public Client? Verify(string id, string secret) => Find(id) is { } client && IsSecretOf(client, secret) ? client : null;

    // approved ones only count if nobody has touched them since
    private static bool IsSameJoin(Client client, JoiningComputer joining)
    {
        if (!HasName(client, joining.Name))
        {
            return false;
        }

        if (client.Approved is null)
        {
            return client.Address == joining.Address;
        }
        return client is { Fresh: true, Group: null, Blocked: null, ApprovedBy: ByServer or ByRule };
    }

    private static string? WhyNoRoom(ClientsFile saved, List<Client> earlier)
    {
        var others = saved.Clients.Except(earlier).ToList();
        if (saved.Approve && others.Count(c => c is { Approved: null, Rejected: null }) >= MaxWaiting)
        {
            return $"{MaxWaiting} computers are already pending approval. Approve or remove some first.";
        }

        if (others.Count >= MaxClients)
        {
            return $"Devices is at its limit of {MaxClients} computers. Remove some first.";
        }
        return null;
    }

    private Client NewClient(string name) => new()
    {
        Id = Ids.New(),
        Computer = name,
        Joined = Now,
    };

    // new secret and uninstall code, whatever had the old ones is out
    private string StartOver(Client client, JoiningComputer joining)
    {
        var secret = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        client.Os = Cut(joining.Os);
        client.Version = Cut(joining.Version);
        client.Address = joining.Address;
        client.LastSeen = Now;
        client.Fresh = true;
        client.SecretHash = Hash(secret);
        NewCode(client);
        return secret;
    }

    private static void TakeReport(Client client, CheckInForm form, string? address)
    {
        var name = form.Computer?.Trim() ?? "";
        if (name.Length is > 0 and <= 64)
        {
            client.Computer = name;
        }

        client.Os = Cut(form.Os) ?? client.Os;
        client.Version = Cut(form.Version) ?? client.Version;
        client.User = string.IsNullOrWhiteSpace(form.User) ? null : Cut(form.User.Trim());
        client.Address = address ?? client.Address;
        client.Dc = form.Dc ?? client.Dc;
        client.Laptop = form.Laptop ?? client.Laptop;
    }

    // everything a check-in can change that's worth a save
    private static object Reported(Client client) => new
    {
        client.Computer,
        client.Os,
        client.Version,
        client.User,
        client.Address,
        client.Dc,
        client.Laptop,
        client.CodeCheck,
        client.CodeHeld,
        client.CodeUsed,
        client.Stopped,
    };

    private static bool IsSecretOf(Client client, string secret) => SecretText.Same(client.SecretHash, Hash(secret));

    private static string Hash(string secret) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));
}
