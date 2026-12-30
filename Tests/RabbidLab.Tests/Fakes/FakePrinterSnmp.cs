using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed class FakePrinterSnmp : IPrinterSnmp
{
    public Dictionary<string, PrinterDevice> Says { get; } = [];

    public List<string> Asked { get; } = [];

    public PrinterDevice Ask(string ip, DateTime now)
    {
        lock (Asked)
        {
            Asked.Add(ip);
        }

        return Says.TryGetValue(ip, out var said) ? said with { At = now } : new PrinterDevice(ip, false, null, null, null, [], now);
    }
}
