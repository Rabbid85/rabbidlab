namespace RabbidLab.Server;

/// <summary>what a check-in changed about a network block</summary>
public enum BlockChange
{
    None,

    /// <summary>unblocked at the computer</summary>
    Opened,

    /// <summary>the client blocked it by itself</summary>
    Adopted,

    /// <summary>the block we asked for is in place</summary>
    Blocked,

    /// <summary>the unblock we asked for is done</summary>
    Unblocked,
}

// the network block, the rest of it is in NetBlocks.cs
public sealed partial class Clients
{
    /// <summary>isSeen when the computer already has it in place</summary>
    public Client? Block(string id, string by, string? why, bool isSeen = false) => Change(id, client =>
    {
        client.Blocked = Now;
        client.BlockedBy = by;
        client.BlockedWhy = string.IsNullOrWhiteSpace(why) ? null : why.Trim();
        client.BlockSeen = isSeen;
        client.UnblockAsked = null;
    });

    public Client? BlockSeen(string id) => Change(id, client => client.BlockSeen = client.Blocked is not null);

    public Client? Unblock(string id) => Change(id, ClearBlock);

    /// <summary>it's offline, so it's unblocked when it's back</summary>
    public Client? UnblockWaits(string id) => Change(id, client => client.UnblockAsked = client.Blocked is null ? null : Now);

    /// <summary>the computer's side of the block against ours</summary>
    public BlockChange CompareBlock(string id, CheckInForm form)
    {
        lock (file.Gate)
        {
            if (Find(id) is not { } client)
            {
                return BlockChange.None;
            }

            var change = client.Blocked is null ? TakeOverBlock(client, form) : UpdateBlock(client, form);
            if (change != BlockChange.None)
            {
                Save(file.Read());
            }
            return change;
        }
    }

    private BlockChange UpdateBlock(Client client, CheckInForm form)
    {
        if (form.Opened is "code" or "admin" or "offline")
        {
            ClearBlock(client);
            return BlockChange.Opened;
        }

        var isBlocked = form.Blocked == true;
        if (client.UnblockAsked is not null && !isBlocked)
        {
            ClearBlock(client);
            return BlockChange.Unblocked;
        }

        if (client.UnblockAsked is null && isBlocked && !client.BlockSeen)
        {
            client.BlockSeen = true;
            return BlockChange.Blocked;
        }
        return BlockChange.None;
    }

    // it saw a watched program and blocked itself
    private BlockChange TakeOverBlock(Client client, CheckInForm form)
    {
        var since = SentTime.Read(form.BlockedSince);
        if (form.Blocked != true || since is null || since <= client.Unblocked)
        {
            return BlockChange.None;
        }

        var why = form.BlockedWhy?.Trim() ?? "";
        client.Blocked = since > Now ? Now : since;
        client.BlockedBy = "The client";
        client.BlockedWhy = why.Length == 0 ? null : why[..Math.Min(why.Length, NetBlocks.MostWhy)];
        client.BlockSeen = true;
        return BlockChange.Adopted;
    }

    private void ClearBlock(Client client)
    {
        client.Blocked = null;
        client.BlockedBy = null;
        client.BlockedWhy = null;
        client.BlockSeen = false;
        client.UnblockAsked = null;
        client.Unblocked = Now;
    }
}
