namespace RabbidLab.Server;

/// <summary>as its server lists it. Ip and Status are null when the port name has no address and nothing is wrong</summary>
public sealed record SharedPrinter(
    string Name,
    string Server,
    string Share,
    string? Driver,
    string? Location,
    string? Description,
    string? Port,
    bool Published,
    string? Ip = null,
    string? Status = null,
    int? Jobs = null);

/// <summary>the printers it shares, or why it couldn't be asked</summary>
public sealed record PrintServerAnswer(List<SharedPrinter> Printers, string? Problem = null);

/// <summary>only reads, and never throws</summary>
public interface IPrintServerProbe
{
    PrintServerAnswer Ask(AdServer server);
}

/// <summary>for the container, there's no Windows to ask with</summary>
public sealed class NoPrintServerProbe : IPrintServerProbe
{
    public PrintServerAnswer Ask(AdServer server) => new([]);
}
