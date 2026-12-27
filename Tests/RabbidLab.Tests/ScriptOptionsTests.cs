using System.Diagnostics;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;
using RabbidLab.Shared;

namespace RabbidLab.Tests;

/// <summary>Scripts that ask for something when they run: what goes into the script, what is refused, the list of services, and what a run does when a script fails.</summary>
public sealed class ScriptOptionsTests : IDisposable
{
    private readonly string data = Path.Combine(Path.GetTempPath(), "rabbidlab-scriptopts-" + Guid.NewGuid().ToString("N"));
    private readonly TestApp app;

    public ScriptOptionsTests()
    {
        Directory.CreateDirectory(data);
        app = new TestApp(data);
    }

    public void Dispose()
    {
        app.Dispose();
        try
        {
            Directory.Delete(data, recursive: true);
        }
        catch (IOException)
        {
            // Left for the temp folder's own cleanup.
        }
    }

    private DeviceScript Script(string id) => app.Services.GetRequiredService<DeviceScripts>().Find("builtin-" + id)!;

    private static Dictionary<string, List<string>> Set(params (string Key, string[] Values)[] values) => values.ToDictionary(v => v.Key, v => v.Values.ToList());

    private static async Task<JsonElement> Json(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>();

    private async Task<HttpClient> Admin()
    {
        var admin = await app.SignedIn();
        (await admin.PostAsJsonAsync("/api/clients/settings", new { approve = false })).EnsureSuccessStatusCode();
        await TestApp.Confirm(admin, "correct horse");
        return admin;
    }

    private async Task<(string Id, HttpClient Client)> Computer(string computer)
    {
        var j = await Json(await app.CreateClient().PostAsJsonAsync("/api/clients/join", new { computer, os = "Windows 11 Pro", version = "1.1.568" }));
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("RabbidLab-Client", $"{j.GetProperty("id").GetString()}:{j.GetProperty("secret").GetString()}");
        return (j.GetProperty("id").GetString()!, client);
    }

    private static async Task<JsonElement> Take(HttpClient client) =>
        Assert.Single((await Json(await client.PostAsync("/api/clients/jobs/take", null))).GetProperty("jobs").EnumerateArray());

    private static async Task Report(HttpClient client, JsonElement taken, params int[] exits) =>
        (await client.PostAsJsonAsync("/api/clients/jobs/done", new { id = taken.GetProperty("id").GetString(), steps = exits.Select(exit => new { exit, output = "", seconds = 1 }) })).EnsureSuccessStatusCode();

    private static async Task<string> Saved(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return (await Json(r)).GetProperty("id").GetString()!;
    }

    [Fact]
    public void What_was_chosen_goes_on_top_of_the_script_as_quoted_variables_and_names_the_step()
    {
        var script = Script("restart-service");
        var set = Set(("action", ["Stop"]), ("services", ["Spooler", "it's’; Remove-Item C:\\"]), ("services.shown", ["Print Spooler", "Odd"]));
        var text = ScriptOptions.TextOf(script, set);
        Assert.StartsWith("$action = 'Stop'\r\n$services = @('Spooler', 'it''s’’; Remove-Item C:\\')\r\n", text);
        Assert.EndsWith(DeviceScripts.Clean(script.Body), text);
        Assert.Equal("Stop Print Spooler and Odd", ScriptOptions.Title(script, set));
        Assert.Equal("Restart Spooler and 2 more services", ScriptOptions.Title(script, Set(("action", ["Restart"]), ("services", ["Spooler", "BITS", "Dhcp"]))));
        Assert.Equal(script.Name, ScriptOptions.Title(script, Set(("services", []))));

        // Only the script's own options are kept, and only their own choices.
        var kept = ScriptOptions.Kept(Script("clear-temp"), Set(("evil", ["x"]), ("days", ["3"])))!;
        Assert.DoesNotContain("evil", kept.Keys);
        Assert.Equal(["3"], kept["days"]);
        Assert.Null(ScriptOptions.Kept(Script("uptime"), Set(("evil", ["x"]))));
    }

    [Fact]
    public void A_step_saved_before_the_script_had_options_does_what_it_did_then()
    {
        Assert.StartsWith("$action = 'Restart'\r\n$services = @('Spooler')\r\n", ScriptOptions.TextOf(Script("restart-service"), null));
        Assert.Null(ScriptOptions.Problem(Script("restart-service"), null));
        Assert.StartsWith("$app = 'Google.Chrome'\r\n", ScriptOptions.TextOf(Script("winget-install"), null));
    }

    [Fact]
    public void A_value_that_cannot_run_is_refused_by_name()
    {
        string? Problem(string id, params (string, string[])[] values) => ScriptOptions.Problem(Script(id), Set(values));

        Assert.Equal("Restart, start or stop services: select at least one service.", Problem("restart-service"));
        Assert.Equal("Restart, start or stop services: select one under Action.", Problem("restart-service", ("action", ["Delete"]), ("services", ["Spooler"])));
        Assert.Equal("Restart, start or stop services: one of the service names is not a service name.", Problem("restart-service", ("services", ["Spool*"])));
        Assert.Equal("Test a connection: enter the address.", Problem("test-connection"));
        Assert.Equal("Test a connection: the address is not valid. Example: fs01", Problem("test-connection", ("address", ["fs01; calc"])));
        Assert.Equal("Test a connection: enter a number from 1 to 65535 under Port.", Problem("test-connection", ("address", ["fs01"]), ("port", ["99999"])));
        Assert.Null(Problem("test-connection", ("address", ["fs01.contoso.com"]), ("port", ["443"])));
    }

    // Every built-in PowerShell script, with awkward values in its options, read by the PowerShell the clients run it with.
    [Fact]
    public async Task Windows_PowerShell_can_read_every_built_in_script()
    {
        var folder = Directory.CreateDirectory(Path.Combine(data, "parse")).FullName;
        var scripts = BuiltInScripts.All.Where(s => s.Language == DeviceScripts.PowerShell).ToList();
        foreach (var script in scripts)
        {
            var set = script.Options.Where(o => o.Kind is ScriptOptions.Text or ScriptOptions.Services).ToDictionary(o => o.Key, _ => new List<string> { "a'b’c\"d`e$(f)" });
            await File.WriteAllTextAsync(Path.Combine(folder, script.Id + ".ps1"), ScriptOptions.TextOf(script, set), new UTF8Encoding(true));
        }
        const string Read = "$n = 0; foreach ($f in Get-ChildItem -LiteralPath $env:RL_SCRIPTS -Filter *.ps1) { $n++; $t = $e = $null; "
            + "[void][Management.Automation.Language.Parser]::ParseFile($f.FullName, [ref]$t, [ref]$e); foreach ($x in $e) { \"$($f.Name) line $($x.Extent.StartLineNumber): $($x.Message)\" } }; \"read $n\"";
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe")) { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (var part in new[] { "-NoProfile", "-NonInteractive", "-Command", Read })
        {
            start.ArgumentList.Add(part);
        }
        start.Environment["RL_SCRIPTS"] = folder;
        using var ps = Process.Start(start)!;
        var said = await ps.StandardOutput.ReadToEndAsync();
        await ps.WaitForExitAsync();
        Assert.Equal($"read {scripts.Count}", said.Trim());
    }

    [Fact]
    public void Every_built_in_script_has_a_topic_and_options_that_can_run_as_they_start()
    {
        Assert.Equal(BuiltInScripts.All.Count, BuiltInScripts.All.Select(s => s.Id).Distinct().Count());
        foreach (var script in BuiltInScripts.All)
        {
            Assert.Contains(script.Topic, BuiltInScripts.Topics);
            Assert.All(script.Options, o => Assert.True(o.Kind is ScriptOptions.Services or ScriptOptions.Text || ScriptOptions.Problem(script, Set((o.Key, [.. o.Value]))) is not { } p || !p.Contains($"under {o.Label}", StringComparison.Ordinal), $"{script.Id} {o.Key}"));
            Assert.All(script.Options.Where(o => o.Minutes.Count > 0), o => Assert.Equal(o.Choices.Count, o.Minutes.Count));
        }
    }

    [Fact]
    public async Task The_services_of_the_computers_a_script_runs_on_are_listed_with_where_they_are_stopped()
    {
        var admin = await Admin();
        var (one, a) = await Computer("SHOP-PC");
        var (two, b) = await Computer("HELP-PC");
        await Computer("OFF-PC");
        var commands = app.Services.GetRequiredService<ClientCommands>();
        async Task Answer(HttpClient client, string spooler)
        {
            var order = await Json(await client.PostAsync("/api/clients/next", null));
            Assert.Equal(AccountOrder.Services, order.GetProperty("action").GetString());
            (await client.PostAsJsonAsync("/api/clients/done", new
            {
                id = order.GetProperty("id").GetString(), ok = true, columns = new[] { "display", "name", "status", "start", "canStop" },
                rows = new[] { new[] { "Print Spooler", "Spooler", spooler, "Automatic", "1" }, new[] { "Clipboard", "cbdhsvc_4f2a1", "Running", "Manual", "1" }, new[] { "Rabbid Lab Client", "RabbidLabClient", "Running", "Automatic", "1" } },
            })).EnsureSuccessStatusCode();
        }
        var answers = Task.WhenAll(Answer(a, "Running"), Answer(b, "Stopped"));
        for (var i = 0; i < 500 && !(commands.Listening(one) && commands.Listening(two)); i++)
        {
            await Task.Delay(10);
        }

        var list = await Json(await admin.PostAsJsonAsync("/api/devices/services", new { groups = new[] { DeviceGroups.Workstations } }));
        await answers;
        Assert.Equal((2, 3), (list.GetProperty("heard").GetInt32(), list.GetProperty("of").GetInt32()));
        var spooler = Assert.Single(list.GetProperty("services").EnumerateArray());
        Assert.Equal(("Spooler", 2, 1, "HELP-PC", true), (spooler.GetProperty("name").GetString(), spooler.GetProperty("on").GetInt32(), spooler.GetProperty("stopped").GetInt32(), spooler.GetProperty("computer").GetString(), spooler.GetProperty("down").GetBoolean()));

        // With nobody to ask, the usual services are there to select.
        var none = await Json(await admin.PostAsJsonAsync("/api/devices/services", new { clients = new[] { "gone" } }));
        Assert.Equal(0, none.GetProperty("heard").GetInt32());
        Assert.Contains(none.GetProperty("services").EnumerateArray(), s => s.GetProperty("name").GetString() == "Spooler");
    }

    [Theory]
    [InlineData("goon", true)]
    [InlineData("stop", false)]
    public async Task A_run_sends_each_script_with_its_options_and_says_whether_the_rest_run_after_a_failure(string fails, bool goOn)
    {
        var admin = await Admin();
        var (_, pc) = await Computer("SHOP-PC");
        object[] steps = [new { kind = "script", pick = "builtin-restart-service", set = Set(("action", ["Restart"]), ("services", ["BITS"])) }, new { kind = "script", pick = "builtin-uptime" }];
        var id = await Saved(await admin.PostAsJsonAsync("/api/jobs", new { name = "Fix it", steps, groups = new[] { DeviceGroups.Workstations }, when = "now", run = true, fails }));

        var taken = await Take(pc);
        var sent = taken.GetProperty("steps").EnumerateArray().ToList();
        Assert.Equal(2, sent.Count);
        Assert.StartsWith("$action = 'Restart'\r\n$services = @('BITS')\r\n", sent[0].GetProperty("text").GetString());
        Assert.Equal(goOn, sent[0].TryGetProperty("goOn", out var go) && go.GetBoolean());

        await Report(pc, taken, goOn ? [1, 0] : [1]);
        app.Services.GetRequiredService<JobRunner>().Tick();
        var run = (await admin.GetFromJsonAsync<JsonElement>($"/api/jobs/{id}/runs")).EnumerateArray().Single();
        Assert.NotEqual("done", run.GetProperty("brief").GetProperty("state").GetString());
        Assert.Equal(["failed", goOn ? "done" : "skipped"], run.GetProperty("steps").EnumerateArray().Select(s => s.GetProperty("state").GetString()));

        var saved = (await admin.GetFromJsonAsync<JsonElement>("/api/jobs")).GetProperty("jobs").EnumerateArray().Single();
        Assert.Equal(fails, saved.GetProperty("fails").GetString());
        Assert.Equal("BITS", saved.GetProperty("steps")[0].GetProperty("set").GetProperty("services")[0].GetString());
    }

    [Fact]
    public async Task A_job_and_a_workflow_with_an_option_left_empty_are_not_saved()
    {
        var admin = await Admin();
        object[] steps = [new { kind = "script", pick = "builtin-restart-service", set = Set(("action", ["Restart"]), ("services", [])) }];
        var job = await admin.PostAsJsonAsync("/api/jobs", new { name = "Fix it", steps, when = "day", at = "02:00" });
        Assert.Equal("Restart, start or stop services: select at least one service.", (await Json(job)).GetProperty("error").GetString());
        var flow = await admin.PostAsJsonAsync("/api/devices/workflows", new { name = "Fix it", when = "approved", steps = new object[] { new { kind = "script", script = "builtin-restart-service", set = Set(("services", [])) } } });
        Assert.False(flow.IsSuccessStatusCode);
        Assert.Contains("select at least one service", await flow.Content.ReadAsStringAsync());
    }
}
