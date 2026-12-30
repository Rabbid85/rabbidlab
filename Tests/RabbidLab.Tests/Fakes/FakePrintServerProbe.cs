using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed class FakePrintServerProbe : IPrintServerProbe
{
    public Dictionary<string, PrintServerAnswer> Answers { get; } = new(StringComparer.OrdinalIgnoreCase);

    public List<string> Asked { get; } = [];

    public PrintServerAnswer Ask(AdServer server)
    {
        lock (Asked)
        {
            Asked.Add(server.Name);
        }

        return Answers.TryGetValue(server.Name, out var answer) ? answer : new([]);
    }
}
