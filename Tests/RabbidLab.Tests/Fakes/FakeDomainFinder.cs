using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed class FakeDomainFinder : IDomainFinder
{
    public Task<IReadOnlyList<string>> Domains(CancellationToken stop) => Task.FromResult<IReadOnlyList<string>>(["contoso.com"]);

    public Task<IReadOnlyList<FoundController>> Controllers(string domain, CancellationToken stop)
    {
        List<FoundController> found = domain switch
        {
            "contoso.com" => [new("dc01.contoso.com", true, 4), new("dc02.contoso.com", false, null)],
            "lab.contoso.com" => [new("dc1.lab.contoso.com", true, 6)],
            _ => [],
        };
        return Task.FromResult<IReadOnlyList<FoundController>>(found);
    }
}
