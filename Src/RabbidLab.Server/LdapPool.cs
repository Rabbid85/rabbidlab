namespace RabbidLab.Server;

/// <summary>keeps a few signed-in connections open, signing in for every click is slow</summary>
public sealed class LdapPool : IDisposable
{
    private const int MaxKept = 4;

    private static readonly TimeSpan MaxIdle = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan NoCheckNeeded = TimeSpan.FromSeconds(30);

    private readonly Func<CancellationToken, Task<ILdap>> open;
    private readonly Lock gate = new();
    private readonly List<Kept> kept = [];
    private readonly Timer sweep;
    private int generation;
    private bool isDisposed;

    public LdapPool(Func<CancellationToken, Task<ILdap>> open)
    {
        this.open = open;
        sweep = new Timer(_ => CloseStale(), null, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1));
    }

    // the generation goes up with every new password, older ones don't come back in
    private sealed record Kept(ILdap Connection, long Opened, long Used, int Generation)
    {
        public bool IsStale => Environment.TickCount64 - Used > MaxIdle.TotalMilliseconds
            || Environment.TickCount64 - Opened > MaxAge.TotalMilliseconds;

        public bool WasJustUsed => Environment.TickCount64 - Used <= NoCheckNeeded.TotalMilliseconds;
    }

    /// <summary>for one request at a time, disposing it gives it back</summary>
    public async Task<ILdap> Take(CancellationToken stop)
    {
        CloseStale();
        while (TakeNewest() is { } next)
        {
            try
            {
                if (next.WasJustUsed || await IsAlive(next.Connection, stop))
                {
                    return new Lease(this, next.Connection, next.Opened, next.Generation);
                }
            }
            catch
            {
                next.Connection.Dispose();
                throw;
            }

            // the domain controller hung up on it
            next.Connection.Dispose();
        }

        int current;
        lock (gate)
        {
            current = generation;
        }

        return new Lease(this, await open(stop), Environment.TickCount64, current);
    }

    /// <summary>drops all of them, the ones in use as soon as they come back</summary>
    public void Flush()
    {
        List<Kept> all;
        lock (gate)
        {
            generation++;
            all = [.. kept];
            kept.Clear();
        }

        Close(all);
    }

    public void Dispose()
    {
        lock (gate)
        {
            isDisposed = true;
        }

        sweep.Dispose();
        Flush();
    }

    private void Return(Kept connection, bool isBroken)
    {
        lock (gate)
        {
            if (!isBroken && !isDisposed && connection.Generation == generation && kept.Count < MaxKept)
            {
                kept.Add(connection);
                return;
            }
        }

        connection.Connection.Dispose();
    }

    // the last one used is the most likely to still work
    private Kept? TakeNewest()
    {
        lock (gate)
        {
            if (kept.Count == 0)
            {
                return null;
            }

            var newest = kept[^1];
            kept.RemoveAt(kept.Count - 1);
            return newest;
        }
    }

    private void CloseStale()
    {
        List<Kept> stale;
        lock (gate)
        {
            stale = [.. kept.Where(connection => connection.IsStale)];
            kept.RemoveAll(stale.Contains);
        }

        Close(stale);
    }

    private static void Close(List<Kept> connections)
    {
        foreach (var connection in connections)
        {
            connection.Connection.Dispose();
        }
    }

    private static async Task<bool> IsAlive(ILdap ldap, CancellationToken stop)
    {
        try
        {
            return await ldap.Read("", ["defaultNamingContext"], stop) is not null;
        }
        catch (Exception e) when (e is DirectoryProblem or LdapRefused)
        {
            return false;
        }
    }

    // any error but a plain no from AD, and it doesn't go back into the pool
    private sealed class Lease(LdapPool pool, ILdap ldap, long opened, int generation) : ILdap
    {
        private bool isBroken;
        private int isReturned;

        public string BaseDn => ldap.BaseDn;

        public bool Encrypted => ldap.Encrypted;

        public Task<List<LdapRow>> Find(string root, string filter, bool subtree, string[] attributes, int limit, CancellationToken stop) =>
            Watch(ldap.Find(root, filter, subtree, attributes, limit, stop));

        public Task<List<LdapRow>> FindDeleted(
            string root,
            string filter,
            bool subtree,
            string[] attributes,
            int limit,
            CancellationToken stop) =>
            Watch(ldap.FindDeleted(root, filter, subtree, attributes, limit, stop));

        public Task<List<LdapRow>> FindChildren(string dn, string[] attributes, int limit, CancellationToken stop) =>
            Watch(ldap.FindChildren(dn, attributes, limit, stop));

        public Task<Dictionary<string, byte[][]>?> ReadAll(string dn, CancellationToken stop) => Watch(ldap.ReadAll(dn, stop));

        public Task<string?> WhoAmI(CancellationToken stop) => Watch(ldap.WhoAmI(stop));

        public Task Add(string dn, IReadOnlyDictionary<string, object[]> attributes, CancellationToken stop) =>
            Watch(ldap.Add(dn, attributes, stop));

        public Task Modify(string dn, IReadOnlyList<LdapMod> changes, CancellationToken stop) => Watch(ldap.Modify(dn, changes, stop));

        public Task Delete(string dn, CancellationToken stop) => Watch(ldap.Delete(dn, stop));

        public Task WriteDacl(string dn, byte[] descriptor, CancellationToken stop) => Watch(ldap.WriteDacl(dn, descriptor, stop));

        public Task Rename(string dn, string rdn, string parent, CancellationToken stop) => Watch(ldap.Rename(dn, rdn, parent, stop));

        public Task Restore(string dn, string newDn, CancellationToken stop) => Watch(ldap.Restore(dn, newDn, stop));

        public void Dispose()
        {
            // twice would lend it to two requests at once
            if (Interlocked.Exchange(ref isReturned, 1) == 0)
            {
                pool.Return(new Kept(ldap, opened, Environment.TickCount64, generation), isBroken);
            }
        }

        private async Task<T> Watch<T>(Task<T> work)
        {
            await Watch((Task) work);
            return await work;
        }

        private async Task Watch(Task work)
        {
            try
            {
                await work;
            }
            catch (Exception e) when (e is not LdapRefused)
            {
                isBroken = true;
                throw;
            }
        }
    }
}
