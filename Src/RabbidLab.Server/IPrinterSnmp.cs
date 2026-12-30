namespace RabbidLab.Server;

/// <summary>toner, drum or waste box. Some is for printers that only know there's some left</summary>
public sealed record PrinterSupply(string Name, int? Percent, bool Some);

/// <summary>what a printer said about itself, or that it didn't answer</summary>
public sealed record PrinterDevice(
    string Ip,
    bool Answered,
    string? Model,
    string? Serial,
    long? Pages,
    List<PrinterSupply> Supplies,
    DateTime At)
{
    public static PrinterDevice Silent(string ip, DateTime at) => new(ip, false, null, null, null, [], at);
}

/// <summary>only reads, and never throws</summary>
public interface IPrinterSnmp
{
    PrinterDevice Ask(string ip, DateTime now);
}
