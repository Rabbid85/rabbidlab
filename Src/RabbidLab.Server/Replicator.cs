using System.DirectoryServices.ActiveDirectory;
using System.Runtime.Versioning;

namespace RabbidLab.Server;

/// <summary>one DC opened for replication</summary>
public interface IReplicaDc : IDisposable
{
    IReadOnlyList<string> Partitions { get; }

    /// <summary>DNS names of the DCs it gets this partition from</summary>
    IReadOnlyList<string> From(string partition);

    /// <summary>gets what that partner has right now, like repadmin /replicate</summary>
    void Pull(string partition, string from);
}

/// <summary>opens DCs for replication, tests have their own</summary>
public interface IReplicator
{
    IReplicaDc Open(string host, string user, string password);
}

[SupportedOSPlatform("windows")]
public sealed class WindowsReplicator : IReplicator
{
    public IReplicaDc Open(string host, string user, string password)
    {
        var context = new DirectoryContext(DirectoryContextType.DirectoryServer, host, user, password);
        return new ReplicaDc(DomainController.GetDomainController(context));
    }

    private sealed class ReplicaDc(DomainController dc) : IReplicaDc
    {
        public IReadOnlyList<string> Partitions { get; } = [.. dc.Partitions.Cast<string>()];

        public IReadOnlyList<string> From(string partition) =>
        [
            .. dc.GetReplicationNeighbors(partition)
                .Cast<ReplicationNeighbor>()
                .Select(neighbor => neighbor.SourceServer)
                .OfType<string>(),
        ];

        public void Pull(string partition, string from) => dc.SyncReplicaFromServer(partition, from);

        public void Dispose() => dc.Dispose();
    }
}

/// <summary>Docker and Linux, only Windows can ask for replication</summary>
public sealed class NoReplicator : IReplicator
{
    public IReplicaDc Open(string host, string user, string password) =>
        throw new ToolProblem($"Syncing domain controllers needs {Product.Title} on Windows.");
}
