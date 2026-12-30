using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace RabbidLab.Client;

/// <summary>the printers in the inventory, and the drivers there are to add one with</summary>
internal static class InventoryPrinters
{
    private const int Lpr = 2;

    public static List<PrinterReport> Read()
    {
        var ports = TcpPorts();
        var printers = new List<PrinterReport>();
        Inventory.Wmi("SELECT Name, DriverName, PortName, Shared, WorkOffline, Location FROM Win32_Printer", row =>
        {
            if (Inventory.Text(row["Name"]) is not { } name)
            {
                return;
            }

            var printer = new PrinterReport
            {
                Name = name,
                Driver = Inventory.Text(row["DriverName"]),
                Port = Inventory.Text(row["PortName"]),
                Location = Inventory.Text(row["Location"]),
                Shared = row["Shared"] is true,
                Offline = row["WorkOffline"] is true,
            };
            SetKind(printer, ports);
            printers.Add(printer);
        });
        return printers.OrderBy(printer => printer.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static List<string> Drivers()
    {
        var drivers = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        Inventory.Wmi("SELECT Name FROM Win32_PrinterDriver", row =>
        {
            // such as HP Universal Printing PCL 6,3,Windows x64
            if (Inventory.Text(row["Name"]) is { } name)
            {
                drivers.Add(name.Split(',')[0].Trim());
            }
        });
        return drivers.ToList();
    }

    private static Dictionary<string, TcpPort> TcpPorts()
    {
        var ports = new Dictionary<string, TcpPort>(StringComparer.OrdinalIgnoreCase);
        Inventory.Wmi("SELECT Name, HostAddress, Protocol FROM Win32_TCPIPPrinterPort", row =>
        {
            if (Inventory.Text(row["Name"]) is { } name)
            {
                ports[name] = new TcpPort
                {
                    Host = Inventory.Text(row["HostAddress"]) ?? "",
                    IsLpr = Convert.ToInt32(row["Protocol"], CultureInfo.InvariantCulture) == Lpr,
                };
            }
        });
        return ports;
    }

    private static void SetKind(PrinterReport printer, Dictionary<string, TcpPort> ports)
    {
        var port = printer.Port ?? "";
        var driver = printer.Driver ?? "";
        if (Has(driver, "Universal Print"))
        {
            printer.Kind = "universal";
        }
        else if (ports.TryGetValue(port, out var tcp))
        {
            printer.Kind = tcp.IsLpr ? "lpr" : "tcpip";
            printer.Address = tcp.Host;
        }
        else if (printer.Name.StartsWith(@"\\", StringComparison.Ordinal))
        {
            printer.Kind = "share";
        }
        else if (port.StartsWith("WSD", StringComparison.OrdinalIgnoreCase))
        {
            printer.Kind = "wsd";
        }
        else if (port.IndexOf("://", StringComparison.Ordinal) > 0)
        {
            printer.Kind = "ipp";
            printer.Address = port;
        }
        else if (port.StartsWith("IPP", StringComparison.OrdinalIgnoreCase))
        {
            printer.Kind = "ipp";
        }
        else if (port.Length == 0
            || port.EndsWith(":", StringComparison.Ordinal)
            || Has(driver, "PDF")
            || Has(driver, "OneNote")
            || Has(driver, "XPS"))
        {
            printer.Kind = "virtual";
        }
    }

    private static bool Has(string text, string part) => text.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0;

    private sealed class TcpPort
    {
        public string Host { get; set; } = "";
        public bool IsLpr { get; set; }
    }
}
