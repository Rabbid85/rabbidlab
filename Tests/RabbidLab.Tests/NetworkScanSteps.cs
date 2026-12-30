using System.Text.Json;
using RabbidLab.Server;

namespace RabbidLab.Tests;

internal static class NetworkScanSteps
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    public static async Task RunNow(this NetworkScan scan, string cidr, ScanOptions? options = null)
    {
        Assert.True(scan.Start("admin", RangeOf(cidr), options));

        while (scan.Busy)
        {
            await Task.Delay(20);
        }
    }

    public static List<NetRange> RangeOf(string cidr) => [new() { Name = "Lab", Cidr = cidr }];

    public static JsonElement Page(this NetworkScan scan, string cidr = "10.10.1.0/24") =>
        JsonSerializer.SerializeToElement(scan.View(true, RangeOf(cidr)), Web);

    public static List<JsonElement> Devices(this NetworkScan scan) => [.. scan.Page().Items("devices")];

    public static JsonElement Device(this NetworkScan scan, string mac) =>
        scan.Devices().Single(device => device.Text("mac") == mac);

    public static bool IsOnline(this JsonElement device) => device.Is("online");
}
