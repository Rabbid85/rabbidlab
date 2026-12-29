namespace RabbidLab.Server;

// decommissioned computers, kept with their history
public sealed partial class Clients
{
    public IReadOnlyList<Client> Gone()
    {
        lock (file.Gate)
        {
            return ByName(file.Read().Gone);
        }
    }

    public Client? FindGone(string id)
    {
        lock (file.Gate)
        {
            return file.Read().Gone.Find(c => c.Id == id);
        }
    }

    /// <summary>only approved ones, null for the rest. Its client uninstalls at its next check-in</summary>
    public Client? Decommission(string id, string by)
    {
        lock (file.Gate)
        {
            if (Find(id) is not { Approved: not null } client)
            {
                return null;
            }

            client.Decommissioned = Now;
            client.DecommissionedBy = by;
            client.Left = null;
            client.Uninstall = true;
            client.RemovalUntil = null;

            var saved = file.Read();
            saved.Clients.Remove(client);
            saved.Gone.Add(client);
            Save(saved);
            return client;
        }
    }

    /// <summary>puts it back. Too late once Left is set, its client is already uninstalling</summary>
    public Client? Recommission(string id)
    {
        lock (file.Gate)
        {
            var client = FindGone(id);
            if (client is null || client.Left is not null)
            {
                return client;
            }

            client.Decommissioned = null;
            client.DecommissionedBy = null;
            client.Uninstall = false;

            var saved = file.Read();
            saved.Gone.Remove(client);
            saved.Clients.Add(client);
            Save(saved);
            return client;
        }
    }

    /// <summary>a decommissioned computer checking in. IsFirst is the first time it hears it has to go</summary>
    public (Client Client, bool IsFirst)? Leaving(string id, string secret)
    {
        lock (file.Gate)
        {
            if (FindGone(id) is not { } client || !IsSecretOf(client, secret))
            {
                return null;
            }

            var isFirst = client.Left is null;
            client.Left ??= Now;
            client.LastSeen = Now;
            Save(file.Read());
            return (client, isFirst);
        }
    }

    /// <summary>for good. Its notes, jobs and inventory are up to the caller</summary>
    public Client? RemoveGone(string id)
    {
        lock (file.Gate)
        {
            return RemoveFrom(file.Read().Gone, id);
        }
    }

    // someone installed the client on it again
    private static void BringBack(Client client)
    {
        client.Decommissioned = null;
        client.DecommissionedBy = null;
        client.Left = null;
        client.Uninstall = false;
        client.RemovalUntil = null;
        client.Stopped = null;
        client.User = null;
    }
}
