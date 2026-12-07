using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;
using RabbidLab.Shared;

namespace RabbidLab.Tests;

/// <summary>Panic mode: everyone out, nobody in, nothing handed to a computer, and off only from the server itself. A test's requests have no address, so they count as another computer.</summary>
public sealed class PanicTests : IDisposable
{
    private readonly string data = Path.Combine(Path.GetTempPath(), "rabbidlab-panic-" + Guid.NewGuid().ToString("N"));
    private readonly TestApp app;

    public PanicTests()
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

    [Fact]
    public async Task Panic_mode_signs_everyone_out_and_lets_nobody_in_until_it_is_off()
    {
        var admin = await app.SignedIn();
        var panic = app.Services.GetRequiredService<Panic>();

        var before = await admin.GetAsync("/api/roles");
        var wrongWord = await admin.PostAsJsonAsync("/api/panic", new { typed = "yes" });
        var on = await admin.PostAsJsonAsync("/api/panic", new { typed = "PANIC" });
        var after = await admin.GetAsync("/api/roles"); // their own session ended with everyone's
        var page = await app.Page().GetFromJsonAsync<JsonElement>("/api/signin");
        var signIn = await app.Page().PostAsJsonAsync("/api/signin", new { username = "admin", password = "correct horse" });
        var off = await admin.PostAsJsonAsync("/api/panic/off", new { });
        var stillOn = panic.On;
        panic.Set(false, "the command line"); // as --panic off does
        var again = await app.Page().PostAsJsonAsync("/api/signin", new { username = "admin", password = "correct horse" });

        Assert.Equal(HttpStatusCode.OK, before.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, wrongWord.StatusCode);
        Assert.Equal(HttpStatusCode.OK, on.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, after.StatusCode);
        Assert.Equal("away", page.GetProperty("panic").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, signIn.StatusCode);
        Assert.Contains(Panic.Away, await signIn.Content.ReadAsStringAsync());
        Assert.False(off.IsSuccessStatusCode); // it is turned off on the server itself
        Assert.True(stillOn);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal("rl.panic", EventAlerts.FromActivity(app.Services.GetRequiredService<ActivityLog>().Recent().First(e => e.Action == "panic.on"))?.Event); // logged, and an alert can fire on it
    }

    [Fact]
    public async Task Someone_whose_roles_do_not_allow_it_cannot_turn_panic_mode_on()
    {
        var admin = await app.SignedIn();
        (await admin.PostAsJsonAsync("/api/accounts", new { username = "temp", password = "temp password" })).EnsureSuccessStatusCode();
        var temp = app.Page();
        (await temp.PostAsJsonAsync("/api/signin", new { username = "temp", password = "temp password" })).EnsureSuccessStatusCode();
        await TestApp.Confirm(temp, "temp password");

        var tried = await temp.PostAsJsonAsync("/api/panic", new { typed = "PANIC" });

        Assert.Equal(HttpStatusCode.Forbidden, tried.StatusCode);
        Assert.False(app.Services.GetRequiredService<Panic>().On);
    }

    [Fact]
    public async Task In_panic_mode_nothing_is_handed_to_a_computer()
    {
        var jobs = app.Services.GetRequiredService<DeviceJobs>();
        var commands = app.Services.GetRequiredService<ClientCommands>();
        var panic = app.Services.GetRequiredService<Panic>();
        var pc = new RabbidLab.Server.Client { Id = "pc1", Computer = "PC1" };
        jobs.Add("admin", DeviceJobs.Script, "Test", [new JobStep { Title = "Test", Language = DeviceScripts.PowerShell, Text = "hostname", Minutes = 1 }], [pc], TimeSpan.FromHours(1));

        panic.Set(true, "admin");
        var taken = jobs.Take("pc1");
        var order = await commands.Send("pc1", new AccountOrder { Action = "list" }, CancellationToken.None);
        var next = await commands.Next("pc1", new CancellationTokenSource(TimeSpan.FromMilliseconds(200)).Token, () => true);
        var cancelled = jobs.CancelWaiting("Panic mode was turned on.");
        panic.Set(false, "admin");
        var later = jobs.Take("pc1");

        Assert.Empty(taken);
        Assert.Contains(Panic.Held, JsonSerializer.Serialize(order));
        Assert.Null(next); // not even told that jobs wait
        Assert.Equal(1, cancelled);
        Assert.Empty(later); // what was cancelled does not start again
    }
}
