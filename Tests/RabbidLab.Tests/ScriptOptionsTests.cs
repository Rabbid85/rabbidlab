using System.Diagnostics;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;
using RabbidLab.Shared;

namespace RabbidLab.Tests;

/// <summary>scripts that ask for something: what goes into the text, what is refused, and what a run does when one fails</summary>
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
            // the temp folder is cleaned up anyway
        }
    }

    private DeviceScript Script(string id) => app.Services.GetRequiredService<DeviceScripts>().Find("builtin-" + id)!;

    private string? Problem(string id, params (string Key, string[] Values)[] chosen) => ScriptOptions.Problem(Script(id), Chosen(chosen));

    private static Dictionary<string, List<string>> Chosen(params (string Key, string[] Values)[] chosen) =>
        chosen.ToDictionary(option => option.Key, option => option.Values.ToList());

    private static async Task<JsonElement> Json(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task Post(HttpClient person, string url, object body)
    {
        var response = await person.PostAsJsonAsync(url, body);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
    }

    private async Task<HttpClient> Admin()
    {
        var admin = await app.SignedIn();
        await Post(admin, "/api/clients/settings", new { approve = false });
        await TestApp.Confirm(admin, "correct horse");
        return admin;
    }

    private async Task<(string Id, HttpClient Client)> Computer(string computer)
    {
        var form = new { computer, os = "Windows 11 Pro", version = "1.1.568" };
        var joined = await Json(await app.CreateClient().PostAsJsonAsync("/api/clients/join", form));
        var id = joined.GetProperty("id").GetString()!;
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "RabbidLab-Client", $"{id}:{joined.GetProperty("secret").GetString()}");
        return (id, client);
    }

    // --- what goes into the script ---
    [Fact]
    public void What_was_chosen_goes_on_top_of_the_script_as_quoted_variables_and_names_the_step()
    {
        var script = Script("restart-service");
        var chosen = Chosen(
            ("action", ["Stop"]),
            ("services", ["Spooler", "it's’; Remove-Item C:\\"]),
            ("services.shown", ["Print Spooler", "Odd"]));

        var text = ScriptOptions.TextOf(script, chosen);

        Assert.StartsWith("$action = 'Stop'\r\n$services = @('Spooler', 'it''s’’; Remove-Item C:\\')\r\n", text);
        Assert.EndsWith(DeviceScripts.Clean(script.Body), text);
        Assert.Equal("Stop Print Spooler and Odd", ScriptOptions.Title(script, chosen));

        var three = Chosen(("action", ["Restart"]), ("services", ["Spooler", "BITS", "Dhcp"]));
        Assert.Equal("Restart Spooler and 2 more services", ScriptOptions.Title(script, three));
        Assert.Equal(script.Name, ScriptOptions.Title(script, Chosen(("services", []))));
    }

    [Fact]
    public void Only_the_options_a_script_has_are_kept()
    {
        var kept = ScriptOptions.Kept(Script("clear-temp"), Chosen(("evil", ["x"]), ("days", ["3"])))!;

        Assert.DoesNotContain("evil", kept.Keys);
        Assert.Equal(["3"], kept["days"]);
        Assert.Null(ScriptOptions.Kept(Script("uptime"), Chosen(("evil", ["x"]))));
    }

    [Fact]
    public void A_step_saved_before_the_script_had_options_does_what_it_did_then()
    {
        var services = Script("restart-service");

        Assert.StartsWith("$action = 'Restart'\r\n$services = @('Spooler')\r\n", ScriptOptions.TextOf(services, null));
        Assert.Null(ScriptOptions.Problem(services, null));
        Assert.StartsWith("$app = 'Google.Chrome'\r\n", ScriptOptions.TextOf(Script("winget-install"), null));
    }

    [Fact]
    public void A_value_that_cannot_run_is_refused_by_name()
    {
        const string Services = "Restart, start or stop services";
        Assert.Equal($"{Services}: select at least one service.", Problem("restart-service"));
        Assert.Equal(
            $"{Services}: select one under Action.",
            Problem("restart-service", ("action", ["Delete"]), ("services", ["Spooler"])));
        Assert.Equal(
            $"{Services}: one of the service names is not a service name.",
            Problem("restart-service", ("services", ["Spool*"])));

        const string Connection = "Test a connection";
        Assert.Equal($"{Connection}: enter the address.", Problem("test-connection"));
        Assert.Equal(
            $"{Connection}: the address is not valid. Example: fs01",
            Problem("test-connection", ("address", ["fs01; calc"])));
        Assert.Equal(
            $"{Connection}: enter a number from 1 to 65535 under Port.",
            Problem("test-connection", ("address", ["fs01"]), ("port", ["99999"])));
        Assert.Null(Problem("test-connection", ("address", ["fs01.contoso.com"]), ("port", ["443"])));
    }

    // --- the built-in ones ---
    // with awkward values in their options, read by the powershell the clients run them with
    [Fact]
    public async Task Windows_PowerShell_can_read_every_built_in_script()
    {
        const string ReadAll = """
            $n = 0
            foreach ($f in Get-ChildItem -LiteralPath $env:RL_SCRIPTS -Filter *.ps1) {
                $n++; $t = $e = $null
                [void][Management.Automation.Language.Parser]::ParseFile($f.FullName, [ref]$t, [ref]$e)
                foreach ($x in $e) { '{0} line {1}: {2}' -f $f.Name, $x.Extent.StartLineNumber, $x.Message }
            }
            'read {0}' -f $n
            """;
        var folder = Directory.CreateDirectory(Path.Combine(data, "parse")).FullName;
        var scripts = BuiltInScripts.All.Where(script => script.Language == DeviceScripts.PowerShell).ToList();
        foreach (var script in scripts)
        {
            var chosen = script.Options
                .Where(option => option.Kind is ScriptOptions.Text or ScriptOptions.Services)
                .ToDictionary(option => option.Key, _ => new List<string> { "a'b’c\"d`e$(f)" });
            var file = Path.Combine(folder, script.Id + ".ps1");
            await File.WriteAllTextAsync(file, ScriptOptions.TextOf(script, chosen), new UTF8Encoding(true));
        }

        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"))
        {
            ArgumentList = { "-NoProfile", "-NonInteractive", "-Command", ReadAll },
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        start.Environment["RL_SCRIPTS"] = folder;
        using var powershell = Process.Start(start)!;
        var output = await powershell.StandardOutput.ReadToEndAsync();
        await powershell.WaitForExitAsync();

        Assert.Equal($"read {scripts.Count}", output.Trim());
    }

    [Fact]
    public void Every_built_in_script_has_a_topic_and_options_that_can_run_as_they_start()
    {
        Assert.Equal(BuiltInScripts.All.Count, BuiltInScripts.All.Select(script => script.Id).Distinct().Count());
        Assert.All(BuiltInScripts.All, script => Assert.Contains(script.Topic, BuiltInScripts.Topics));

        foreach (var script in BuiltInScripts.All)
        {
            foreach (var option in script.Options)
            {
                Assert.True(option.Minutes.Count == 0 || option.Minutes.Count == option.Choices.Count, $"{script.Id} {option.Key}");

                // these two start empty
                if (option.Kind is not (ScriptOptions.Services or ScriptOptions.Text))
                {
                    var problem = ScriptOptions.Problem(script, Chosen((option.Key, [.. option.Value]))) ?? "";
                    Assert.DoesNotContain($"under {option.Label}", problem);
                }
            }
        }
    }

    // --- the services to choose from ---
    [Fact]
    public async Task The_services_of_the_computers_a_script_runs_on_are_listed_with_where_they_are_stopped()
    {
        var admin = await Admin();
        var (shop, shopClient) = await Computer("SHOP-PC");
        var (help, helpClient) = await Computer("HELP-PC");
        await Computer("OFF-PC");
        var commands = app.Services.GetRequiredService<ClientCommands>();
        var answers = Task.WhenAll(AnswerServices(shopClient, "Running"), AnswerServices(helpClient, "Stopped"));
        for (var tries = 0; tries < 500 && !(commands.Listening(shop) && commands.Listening(help)); tries++)
        {
            await Task.Delay(10);
        }

        var list = await Json(await admin.PostAsJsonAsync("/api/devices/services", new { groups = new[] { DeviceGroups.Workstations } }));
        await answers;

        Assert.Equal(2, list.GetProperty("heard").GetInt32());
        Assert.Equal(3, list.GetProperty("of").GetInt32());
        // not the one of a person, and not the client's own
        var spooler = Assert.Single(list.GetProperty("services").EnumerateArray());
        Assert.Equal("Spooler", spooler.GetProperty("name").GetString());
        Assert.Equal(2, spooler.GetProperty("on").GetInt32());
        Assert.Equal(1, spooler.GetProperty("stopped").GetInt32());
        Assert.Equal("HELP-PC", spooler.GetProperty("computer").GetString());
        Assert.True(spooler.GetProperty("down").GetBoolean());
    }

    [Fact]
    public async Task With_nobody_to_ask_the_usual_services_are_listed()
    {
        var admin = await Admin();

        var list = await Json(await admin.PostAsJsonAsync("/api/devices/services", new { clients = new[] { "gone" } }));

        Assert.Equal(0, list.GetProperty("heard").GetInt32());
        Assert.Contains(list.GetProperty("services").EnumerateArray(), service => service.GetProperty("name").GetString() == "Spooler");
    }

    private static async Task AnswerServices(HttpClient client, string spooler)
    {
        var order = await Json(await client.PostAsync("/api/clients/next", null));
        Assert.Equal(AccountOrder.Services, order.GetProperty("action").GetString());

        string[][] rows =
        [
            ["Print Spooler", "Spooler", spooler, "Automatic", "1"],
            ["Clipboard", "cbdhsvc_4f2a1", "Running", "Manual", "1"],
            ["Rabbid Lab Client", "RabbidLabClient", "Running", "Automatic", "1"],
        ];
        await Post(client, "/api/clients/done", new
        {
            id = order.GetProperty("id").GetString(),
            ok = true,
            columns = new[] { "display", "name", "status", "start", "canStop" },
            rows,
        });
    }

    // --- in a job ---
    [Theory]
    [InlineData("goon", true)]
    [InlineData("stop", false)]
    public async Task A_run_sends_each_script_with_its_options_and_says_whether_the_rest_run_after_a_failure(string fails, bool goesOn)
    {
        var admin = await Admin();
        var (_, client) = await Computer("SHOP-PC");
        object[] steps =
        [
            new { kind = "script", pick = "builtin-restart-service", set = Chosen(("action", ["Restart"]), ("services", ["BITS"])) },
            new { kind = "script", pick = "builtin-uptime" },
        ];
        var groups = new[] { DeviceGroups.Workstations };
        var form = new { name = "Fix it", steps, groups, when = "now", run = true, fails };
        var saved = await Json(await admin.PostAsJsonAsync("/api/jobs", form));

        var taken = await Json(await client.PostAsync("/api/clients/jobs/take", null));
        var work = Assert.Single(taken.GetProperty("jobs").EnumerateArray());
        var sent = work.GetProperty("steps").EnumerateArray().ToList();
        Assert.Equal(2, sent.Count);
        Assert.StartsWith("$action = 'Restart'\r\n$services = @('BITS')\r\n", sent[0].GetProperty("text").GetString());
        Assert.Equal(goesOn, sent[0].TryGetProperty("goOn", out var goOn) && goOn.GetBoolean());

        int[] exits = goesOn ? [1, 0] : [1];
        var report = new
        {
            id = work.GetProperty("id").GetString(),
            steps = exits.Select(exit => new { exit, output = "", seconds = 1 }),
        };
        await Post(client, "/api/clients/jobs/done", report);
        app.Services.GetRequiredService<JobRunner>().Tick();

        var runs = await admin.GetFromJsonAsync<JsonElement>($"/api/jobs/{saved.GetProperty("id").GetString()}/runs");
        var run = Assert.Single(runs.EnumerateArray());
        var states = run.GetProperty("steps").EnumerateArray().Select(step => step.GetProperty("state").GetString());
        Assert.NotEqual("done", run.GetProperty("brief").GetProperty("state").GetString());
        Assert.Equal(["failed", goesOn ? "done" : "skipped"], states);

        var jobs = await admin.GetFromJsonAsync<JsonElement>("/api/jobs");
        var job = Assert.Single(jobs.GetProperty("jobs").EnumerateArray());
        Assert.Equal(fails, job.GetProperty("fails").GetString());
        Assert.Equal("BITS", job.GetProperty("steps")[0].GetProperty("set").GetProperty("services")[0].GetString());
    }

    [Fact]
    public async Task A_job_with_an_option_left_empty_is_not_saved()
    {
        var admin = await Admin();
        var chosen = Chosen(("action", ["Restart"]), ("services", []));
        object[] steps = [new { kind = "script", pick = "builtin-restart-service", set = chosen }];

        var response = await admin.PostAsJsonAsync("/api/jobs", new { name = "Fix it", steps, when = "day", at = "02:00" });

        var answer = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Restart, start or stop services: select at least one service.", answer.GetProperty("error").GetString());
    }
}
