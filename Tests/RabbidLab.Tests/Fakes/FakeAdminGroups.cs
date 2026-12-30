using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed class FakeAdminGroups : IAdminGroups
{
    public List<IReadOnlyCollection<string>> Asked { get; } = [];

    public Task<Dictionary<string, AdminGroup>?> People(IReadOnlyCollection<string> sids, CancellationToken stop)
    {
        Asked.Add(sids);
        var domainAdmins = sids.Where(sid => sid.EndsWith("-512", StringComparison.Ordinal));
        var people = domainAdmins.ToDictionary(sid => sid, _ => new AdminGroup(
            [new("acole", "Avery Cole", true), new("mbrooks", "Morgan Brooks", true)],
            false));
        return Task.FromResult<Dictionary<string, AdminGroup>?>(people);
    }
}
