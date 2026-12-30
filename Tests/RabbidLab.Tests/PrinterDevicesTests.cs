using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed class PrinterDevicesTests : AppTests
{
    // A computer that joined, was approved and sent the printers it has.
    private async Task Computer(HttpClient admin, params object[] printers)
    {
        var joined = await App.CreateClient().PostAsJsonAsync("/api/clients/join", new
        {
            computer = "CONTOSO-LT-022",
            os = "Windows 11 Pro",
            version = "1.1.190",
        }).Json();
        var (id, secret) = (joined.Text("id"), joined.Text("secret"));
        await admin.PostAsync($"/api/clients/{id}/approve", null).Ok();
        var client = App.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("RabbidLab-Client", $"{id}:{secret}");
        await client.PostAsJsonAsync("/api/clients/inventory", new { model = "OptiPlex 7090", printers }).Ok();
    }

    [Fact]
    public async Task The_printers_computers_have_are_asked_once_at_their_own_private_addresses_and_say_their_model_and_supplies()
    {
        var admin = await App.SignedIn();
        await Computer(
            admin,
            new
            {
                name = "Front office",
                driver = "HP Universal Printing PCL 6",
                port = "IP_10.1.2.30",
                kind = "tcpip",
                address = "10.1.2.30",
            },
            new
            {
                name = "NPI1A2B3C (HP Color LaserJet MFP M281fdw)",
                driver = "Microsoft IPP Class Driver",
                port = "WSD-6d91f834",
                kind = "wsd",
                location = "http://10.1.3.20:3911/",
            },
            new { name = "Somewhere else", driver = "Generic", port = "IP_8.8.8.8", kind = "tcpip", address = "8.8.8.8" },
            new { name = "Microsoft Print to PDF", driver = "Microsoft Print To PDF", port = "PORTPROMPT:", kind = "virtual" });
        App.PrinterSnmp.Says["10.1.3.20"] = new PrinterDevice("10.1.3.20", true, "HP Color LaserJet MFP M281fdw", "VNB123", 1955,
            [new("Black Cartridge HP CF500A", 68, false), new("Cyan Cartridge HP CF501A", 4, false)], DateTime.UtcNow);

        var list = (await admin.GetJson("/api/devices/printers")).Items("printers").ToDictionary(p => p.Text("name"));
        var first = await admin.GetJson("/api/devices/printers/supplies");
        var second = await admin.GetJson("/api/devices/printers/supplies?again=true"); // the first Refresh does ask again
        var third = await admin.GetJson("/api/devices/printers/supplies?again=true"); // and not again within the minute

        Assert.Equal("10.1.2.30", list["Front office"].Text("ip"));
        Assert.Equal("10.1.3.20", list["NPI1A2B3C (HP Color LaserJet MFP M281fdw)"].Text("ip"));
        Assert.Equal(JsonValueKind.Null, list["Somewhere else"].GetProperty("ip").ValueKind); // not a private address: never asked
        Assert.False(first.Is("asking"));

        var printer = first.Items("devices").Single(d => d.Text("ip") == "10.1.3.20");
        Assert.Equal("HP Color LaserJet MFP M281fdw", printer.Text("model"));
        Assert.Equal(1955, printer.GetProperty("pages").GetInt64());
        Assert.Equal(4, printer.GetProperty("supplies")[1].Number("percent"));
        Assert.False(first.Items("devices").Single(d => d.Text("ip") == "10.1.2.30").Is("answered"));
        Assert.Equal(2, second.Items("devices").Count);
        Assert.Equal(2, third.Items("devices").Count);
        Assert.Equal(["10.1.2.30", "10.1.2.30", "10.1.3.20", "10.1.3.20"], App.PrinterSnmp.Asked.Order());
    }

    [Fact]
    public async Task Supply_levels_take_the_permission_to_see_devices()
    {
        var admin = await App.SignedIn();
        await admin.PostAsJsonAsync("/api/accounts", new { username = "nobody1", password = "user password" }).Ok();
        var user = App.Page();
        await user.PostAsJsonAsync("/api/signin", new { username = "nobody1", password = "user password" }).Ok();

        Assert.Equal(HttpStatusCode.Forbidden, await user.GetAsync("/api/devices/printers/supplies").Status());
        Assert.Empty(App.PrinterSnmp.Asked);
    }

    [Theory]
    [InlineData("Black Cartridge", 68L, 100L, 68, false)]
    [InlineData("Black Toner", 1200L, 6000L, 20, false)]
    [InlineData("Black Toner", 7000L, 6000L, 100, false)] // a printer that counts past full
    [InlineData("Toner", -3L, -2L, null, true)] // only says there's some left
    [InlineData("Waste box", -2L, -2L, null, false)] // doesn't know
    [InlineData("Drum", 50L, 0L, null, false)] // no size to measure against
    public void A_supply_is_a_percentage_when_the_printer_gives_a_level_and_a_size(
        string name,
        long level,
        long max,
        int? percent,
        bool some)
    {
        var supply = PrinterSnmp.Supply(name, level, max);

        Assert.Equal(new PrinterSupply(name, percent, some), supply);
    }

    [Fact]
    public void An_empty_supply_slot_is_no_supply() => Assert.Null(PrinterSnmp.Supply("  ", 50, 100));

    [Theory]
    [InlineData(
        "HP Color LaserJet MFP M281fdw",
        "HP ETHERNET MULTI-ENVIRONMENT,SN:VNB1,FN:1,PID:HP Color LaserJet MFP M281fdw",
        "HP Color LaserJet MFP M281fdw")]
    [InlineData(null, "HP ETHERNET MULTI-ENVIRONMENT,SN:VNB1,FN:1,SVCID:2,PID:HP LaserJet 400 M401dn", "HP LaserJet 400 M401dn")]
    [InlineData(null, "KONICA MINOLTA bizhub C308", "KONICA MINOLTA bizhub C308")]
    [InlineData(" ", null, null)]
    public void The_model_is_the_printers_own_name_for_itself(string? device, string? description, string? model) =>
        Assert.Equal(model, PrinterSnmp.Model(device, description));

    [Theory]
    [InlineData("tcpip", "10.1.2.30", null, null, "10.1.2.30")]
    [InlineData("lpr", "172.20.1.9", null, null, "172.20.1.9")]
    [InlineData("tcpip", "printer7.contoso.com", "IP_10.1.7.7", null, "10.1.7.7")] // a name for an address: the port's name still says
    [InlineData("wsd", null, "WSD-6d91", "http://10.1.3.20:3911/", "10.1.3.20")]
    [InlineData("wsd", null, "WSD-6d91", "Second floor", null)]
    [InlineData("tcpip", "8.8.8.8", "IP_8.8.8.8", null, null)] // out on the internet: not asked
    [InlineData("virtual", null, "PORTPROMPT:", null, null)]
    public void A_printers_own_address_comes_from_its_port_or_its_location(string kind, string? address, string? port, string? location, string? ip) =>
        Assert.Equal(ip, PrinterDevices.IpOf(new DevicePrinter { Name = "P", Kind = kind, Address = address, Port = port, Location = location }));
}
