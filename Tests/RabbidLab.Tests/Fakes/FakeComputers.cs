using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed class FakeComputers : IHardeningComputers
{
    public List<ClientComputer> Machines { get; } = [];

    public IReadOnlyList<ClientComputer> List() => Machines;
}
