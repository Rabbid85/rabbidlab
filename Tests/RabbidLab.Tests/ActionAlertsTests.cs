using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

/// <summary>Three more things an alert can be for: an action run on a computer, many of them from one person, and someone signing in to or out of a computer.</summary>
public sealed class ActionAlertsTests : IDisposable
{
    private readonly string data = Path.Combine(Path.GetTempPath(), "rabbidlab-actions-" + Guid.NewGuid().ToString("N"));
    private readonly TestApp app;

    public ActionAlertsTests()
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

    private static async Task<JsonElement> Json(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>();

    private static ActivityEntry Act(string action, string title, string by = "priya", string result = "ok", string? detail = null) => new(DateTime.UtcNow, by, "10.0.0.5", "clients", action, title, result, detail);

    [Fact]
    public void What_someone_runs_on_a_computer_becomes_an_action_by_them_and_what_failed_or_a_client_did_does_not()
    {
        var job = EventAlerts.FromActivity(Act("job.run", "Ran Restart on PC-SHOP"));
        var shell = EventAlerts.FromActivity(Act("tools.shell", "Ran a command on PC-ACCOUNTING", detail: "Get-Process"));
        var registry = EventAlerts.FromActivity(Act("tools.registry.set", "Set Start on DC01"));
        var block = EventAlerts.FromActivity(Act("client.block", "Blocked the network on LT-SALES", detail: "Stolen."));

        Assert.Equal(("rl.action", "priya", "PC-SHOP"), (job?.Event, job?.Subject, job?.Computer));
        Assert.Equal(("rl.action", "PC-ACCOUNTING"), (shell?.Event, shell?.Computer));
        Assert.Contains("Get-Process", shell!.Text);
        Assert.Equal(("rl.action", "DC01"), (registry?.Event, registry?.Computer));
        Assert.Equal(("rl.action", "LT-SALES"), (block?.Event, block?.Computer));
        Assert.Null(EventAlerts.FromActivity(Act("tools.shell", "Could not run a command on PC-SHOP", result: "failed")));
        Assert.Null(EventAlerts.FromActivity(Act("client.block.self", "The client on PC-SHOP blocked its network", by: "The client on PC-SHOP")));
        Assert.Null(EventAlerts.FromActivity(Act("script.save", "Saved the script Clean up")));
    }

    [Fact]
    public async Task Many_actions_from_one_person_go_off_at_the_count_for_that_person_alone()
    {
        var admin = await app.SignedIn();
        (await admin.PostAsJsonAsync("/api/event-alerts/rules", new { @event = "rl.action.many", times = 3, minutes = 10 })).EnsureSuccessStatusCode();
        (await admin.PostAsJsonAsync("/api/event-alerts/rules", new { @event = "rl.action", conditions = new[] { new { field = "computer", op = "is", value = "DC01" } } })).EnsureSuccessStatusCode();
        var alerts = app.Services.GetRequiredService<EventAlerts>();
        AlertFact By(string who, string pc) => EventAlerts.FromActivity(Act("job.run", $"Ran Restart on {pc}", who))! with { At = app.Clock.GetUtcNow().UtcDateTime };

        var first = await alerts.Handle(By("priya", "PC-1"), CancellationToken.None);
        var other = await alerts.Handle(By("owen", "PC-2"), CancellationToken.None);
        var second = await alerts.Handle(By("priya", "PC-3"), CancellationToken.None);
        var third = await alerts.Handle(By("priya", "PC-4"), CancellationToken.None);
        var onDc = await alerts.Handle(By("owen", "DC01"), CancellationToken.None);
        var fired = alerts.Fired();

        Assert.Equal((0, 0, 0, 1, 1), (first, other, second, third, onDc));
        Assert.Contains(fired, f => f.Event == "rl.action.many" && f.Subject == "priya" && f.Text.StartsWith("3 times in 10 minutes.", StringComparison.Ordinal));
        Assert.Contains(fired, f => f.Event == "rl.action" && f.Title == "Ran Restart on DC01");
    }

    [Fact]
    public async Task A_sign_in_or_sign_out_a_client_tells_is_on_the_computer_and_sets_off_the_alert_for_it()
    {
        var admin = await app.SignedIn();
        var joined = await Json(await app.CreateClient().PostAsJsonAsync("/api/clients/join", new { computer = "PC-SHOP", os = "Windows 11 Pro", version = "1.1.507" }));
        var id = joined.GetProperty("id").GetString()!;
        (await admin.PostAsync($"/api/clients/{id}/approve", null)).EnsureSuccessStatusCode();
        var pc = app.CreateClient();
        pc.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("RabbidLab-Client", $"{id}:{joined.GetProperty("secret").GetString()}");
        (await admin.PostAsJsonAsync("/api/event-alerts/rules", new { @event = "dev.session", conditions = new[] { new { field = "session", op = "is", value = "out" }, new { field = "account", op = "is", value = "shop" } } })).EnsureSuccessStatusCode();

        var signedIn = await pc.PostAsJsonAsync("/api/clients/session", new { what = "in", user = @"AMW\shop" });
        var signedOut = await pc.PostAsJsonAsync("/api/clients/session", new { what = "out", user = @"AMW\shop" });
        var someoneElse = await pc.PostAsJsonAsync("/api/clients/session", new { what = "out", user = @"AMW\dana" });
        var odd = await pc.PostAsJsonAsync("/api/clients/session", new { what = "locked", user = @"AMW\shop" });
        var stranger = await app.CreateClient().PostAsJsonAsync("/api/clients/session", new { what = "in", user = @"AMW\shop" });
        var activity = await admin.GetStringAsync($"/api/clients/{id}/activity");
        var fired = app.Services.GetRequiredService<EventAlerts>().Fired();

        Assert.True(signedIn.IsSuccessStatusCode);
        Assert.True(signedOut.IsSuccessStatusCode);
        Assert.True(someoneElse.IsSuccessStatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, odd.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, stranger.StatusCode);
        Assert.Contains("Signed in", activity);
        Assert.Contains("Signed out", activity);
        Assert.Equal(@"AMW\shop signed out of PC-SHOP", Assert.Single(fired).Title);
    }
}
