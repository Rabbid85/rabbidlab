using System.Net;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;
using RabbidLab.Shared;

namespace RabbidLab.Tests;

public sealed class WmiTests : AppTests
{
    [Fact]
    public async Task A_query_goes_to_each_computer_and_its_rows_come_back()
    {
        var admin = await App.Admin();
        var (shop, shopClient) = await App.Join("SHOP-PC");
        var (old, _) = await App.Join("OLD-PC", version: "1.1.168");
        var (away, _) = await App.Join("AWAY-PC");

        var served = await App.Answer(shop, shopClient, o => new
        {
            id = o.Text("id"), ok = true,
            columns = new[] { "Manufacturer", "ReleaseDate" }, kinds = new[] { "text", "date" },
            rows = new[] { new[] { "Dell Inc.", "2026-07-12 20:00:00" } }, more = false,
        });
        var response = await admin.PostAsJsonAsync("/api/devices/wmi", new
        {
            clients = new[] { shop, old, away },
            space = "",
            query = "SELECT Manufacturer, ReleaseDate FROM Win32_BIOS",
        });
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());

        // The order carried the query and the namespace it runs in.
        var order = await served;
        Assert.Equal(AccountOrder.Wmi, order.Text("action"));
        Assert.Equal(@"root\cimv2", order.Text("space"));
        Assert.Equal("SELECT Manufacturer, ReleaseDate FROM Win32_BIOS", order.Text("query"));

        var results = (await response.Json()).Items("results");
        Assert.Equal(3, results.Count);

        var mine = results[0];
        Assert.True(mine.Is("ok"));
        Assert.Equal("SHOP-PC", mine.Text("computer"));
        Assert.Equal("ReleaseDate", mine.GetProperty("columns")[1].GetString());
        Assert.Equal("date", mine.GetProperty("kinds")[1].GetString());
        Assert.Equal("Dell Inc.", mine.GetProperty("rows")[0][0].GetString());

        // An older client isn't asked; one that isn't listening says so.
        Assert.False(results[1].Is("ok"));
        Assert.Contains("1.1.173", results[1].Text("error"));
        Assert.Contains("isn't connected", results[2].Text("error"));

        // Each query is in the activity log, with what was asked.
        var log = await admin.GetJson("/api/activity");
        Assert.Contains("Ran a WMI query on 3 computers", log.GetRawText());
        Assert.Contains("Win32_BIOS", log.GetRawText());
    }

    [Fact]
    public async Task A_computer_that_cant_read_it_says_why()
    {
        var admin = await App.Admin();
        var (id, client) = await App.Join("SHOP-PC");
        var served = await App.Answer(id, client, o => new { id = o.Text("id"), ok = false, error = "Class not found in root\\cimv2." });
        var response = await admin.PostAsJsonAsync("/api/devices/wmi", new { clients = new[] { id }, query = "SELECT * FROM Win32_Nothing" });
        await served;
        var one = (await response.Json()).GetProperty("results")[0];
        Assert.False(one.Is("ok"));
        Assert.Equal("Class not found in root\\cimv2.", one.Text("error"));
    }

    [Fact]
    public async Task The_class_list_comes_from_one_computer()
    {
        var admin = await App.Admin();
        var (id, client) = await App.Join("SHOP-PC");
        var served = await App.Answer(id, client, o => new
        {
            id = o.Text("id"), ok = true, spaces = new[] { @"root\cimv2\mdm" }, classes = new[] { "Win32_BIOS", "Win32_Process" },
        });
        var response = await admin.PostAsJsonAsync("/api/devices/wmi/classes", new { clients = new[] { id }, space = @"root\cimv2" });
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        Assert.Equal(AccountOrder.WmiClasses, (await served).Text("action"));

        var listed = await response.Json();
        Assert.Equal(@"root\cimv2\mdm", listed.GetProperty("spaces")[0].GetString());
        Assert.Equal("Win32_Process", listed.GetProperty("classes")[1].GetString());
    }

    [Fact]
    public async Task Only_reads_only_this_computers_namespaces_and_only_with_the_right()
    {
        // What may be asked, on both sides (the client checks again).
        Assert.Null(WmiAsk.BadQuery("select * from Win32_BIOS"));
        Assert.Null(WmiAsk.BadQuery("ASSOCIATORS OF {Win32_Service.Name='Spooler'}"));
        Assert.Null(WmiAsk.BadQuery("REFERENCES OF {Win32_Service.Name='Spooler'}"));
        Assert.NotNull(WmiAsk.BadQuery("DELETE FROM Win32_BIOS"));
        Assert.NotNull(WmiAsk.BadQuery("   "));
        Assert.NotNull(WmiAsk.BadQuery("SELECT " + new string('x', WmiAsk.MaxQuery)));
        Assert.Null(WmiAsk.BadSpace(null));
        Assert.Null(WmiAsk.BadSpace(@"root\cimv2\Security\MicrosoftVolumeEncryption"));
        Assert.Null(WmiAsk.BadSpace("root/wmi"));
        Assert.NotNull(WmiAsk.BadSpace(@"\\dc01\root\cimv2"));
        Assert.NotNull(WmiAsk.BadSpace(@"root\..\x"));

        var admin = await App.Admin();
        var (id, _) = await App.Join("SHOP-PC");
        Assert.Equal(
            HttpStatusCode.BadRequest,
            await admin.PostAsJsonAsync("/api/devices/wmi", new { clients = new[] { id }, query = "DELETE FROM Win32_BIOS" }).Status());
        Assert.Equal(
            HttpStatusCode.BadRequest,
            await admin.PostAsJsonAsync("/api/devices/wmi", new
            {
                clients = new[] { id },
                space = @"\\dc01\root\cimv2",
                query = "SELECT * FROM Win32_BIOS",
            }).Status());
        Assert.Equal(
            HttpStatusCode.BadRequest,
            await admin.PostAsJsonAsync("/api/devices/wmi", new
            {
                clients = Array.Empty<string>(),
                query = "SELECT * FROM Win32_BIOS",
            }).Status());

        var many = Enumerable.Range(0, WmiApi.MostComputers + 1).Select(i => $"pc{i}").ToArray();
        Assert.Equal(
            HttpStatusCode.BadRequest,
            await admin.PostAsJsonAsync("/api/devices/wmi", new { clients = many, query = "SELECT * FROM Win32_BIOS" }).Status());

        // Someone whose roles don't have it gets nowhere.
        App.Services.GetRequiredService<Accounts>().Add("mlopez", "user password", Roles.User);
        var user = App.Page();
        await user.PostAsJsonAsync("/api/signin", new { username = "mlopez", password = "user password" }).Ok();
        Assert.Equal(
            HttpStatusCode.Forbidden,
            await user.PostAsJsonAsync("/api/devices/wmi", new { clients = new[] { id }, query = "SELECT * FROM Win32_BIOS" }).Status());
        Assert.Equal(
            HttpStatusCode.Forbidden,
            await user.PostAsJsonAsync("/api/devices/wmi/classes", new { clients = new[] { id } }).Status());
    }
}
