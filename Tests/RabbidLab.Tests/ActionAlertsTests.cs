using System.Net;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed class ActionAlertsTests : AppTests
{
    private static ActivityEntry Act(string action, string title, string by = "priya", string result = "ok", string? detail = null) =>
        new(DateTime.UtcNow, by, "10.0.0.5", "clients", action, title, result, detail);

    [Fact]
    public void What_someone_runs_on_a_computer_becomes_an_action_by_them_and_what_failed_or_a_client_did_does_not()
    {
        var job = AlertFacts.FromActivity(Act("job.run", "Ran Restart on PC-SHOP"));
        var shell = AlertFacts.FromActivity(Act("tools.shell", "Ran a command on PC-ACCOUNTING", detail: "Get-Process"));
        var registry = AlertFacts.FromActivity(Act("tools.registry.set", "Set Start on DC01"));
        var block = AlertFacts.FromActivity(Act("client.block", "Blocked the network on LT-SALES", detail: "Stolen."));

        Assert.Equal(("rl.action", "priya", "PC-SHOP"), (job?.Event, job?.Subject, job?.Computer));
        Assert.Equal(("rl.action", "PC-ACCOUNTING"), (shell?.Event, shell?.Computer));
        Assert.Contains("Get-Process", shell!.Text);
        Assert.Equal(("rl.action", "DC01"), (registry?.Event, registry?.Computer));
        Assert.Equal(("rl.action", "LT-SALES"), (block?.Event, block?.Computer));
        Assert.Null(AlertFacts.FromActivity(Act("tools.shell", "Could not run a command on PC-SHOP", result: "failed")));
        Assert.Null(
            AlertFacts.FromActivity(Act("client.block.self", "The client on PC-SHOP blocked its network", by: "The client on PC-SHOP")));
        Assert.Null(AlertFacts.FromActivity(Act("script.save", "Saved the script Clean up")));
    }

    [Fact]
    public async Task Many_actions_from_one_person_go_off_at_the_count_for_that_person_alone()
    {
        var admin = await App.SignedIn();
        await admin.PostAsJsonAsync("/api/event-alerts/rules", new { @event = "rl.action.many", times = 3, minutes = 10 }).Ok();
        await admin.PostAsJsonAsync("/api/event-alerts/rules", new
        {
            @event = "rl.action",
            conditions = new[] { new { field = "computer", op = "is", value = "DC01" } },
        }).Ok();
        var alerts = App.Services.GetRequiredService<EventAlerts>();
        AlertFact By(string who, string pc) =>
            AlertFacts.FromActivity(Act("job.run", $"Ran Restart on {pc}", who))! with { At = App.Clock.GetUtcNow().UtcDateTime };

        var first = await alerts.Handle(By("priya", "PC-1"), CancellationToken.None);
        var other = await alerts.Handle(By("owen", "PC-2"), CancellationToken.None);
        var second = await alerts.Handle(By("priya", "PC-3"), CancellationToken.None);
        var third = await alerts.Handle(By("priya", "PC-4"), CancellationToken.None);
        var onDc = await alerts.Handle(By("owen", "DC01"), CancellationToken.None);
        var fired = alerts.Fired();

        Assert.Equal((0, 0, 0, 1, 1), (first, other, second, third, onDc));
        Assert.Contains(
            fired,
            alert => alert.Event == "rl.action.many"
                && alert.Subject == "priya"
                && alert.Text.StartsWith("3 times in 10 minutes.", StringComparison.Ordinal));
        Assert.Contains(fired, alert => alert.Event == "rl.action" && alert.Title == "Ran Restart on DC01");
    }

    [Fact]
    public async Task A_sign_in_or_sign_out_a_client_tells_is_on_the_computer_and_sets_off_the_alert_for_it()
    {
        var admin = await App.SignedIn();
        var (id, pc) = await App.Join("PC-SHOP");
        await admin.Approve(id);
        await admin.PostAsJsonAsync("/api/event-alerts/rules", new
        {
            @event = "dev.session",
            conditions = new[]
            {
                new { field = "session", op = "is", value = "out" },
                new { field = "account", op = "is", value = "shop" },
            },
        }).Ok();

        var signedIn = await pc.PostAsJsonAsync("/api/clients/session", new { what = "in", user = @"CONTOSO\shop" });
        var signedOut = await pc.PostAsJsonAsync("/api/clients/session", new { what = "out", user = @"CONTOSO\shop" });
        var someoneElse = await pc.PostAsJsonAsync("/api/clients/session", new { what = "out", user = @"CONTOSO\dana" });
        var odd = await pc.PostAsJsonAsync("/api/clients/session", new { what = "locked", user = @"CONTOSO\shop" });
        var stranger = await App.CreateClient().PostAsJsonAsync("/api/clients/session", new { what = "in", user = @"CONTOSO\shop" });
        var activity = await admin.GetStringAsync($"/api/clients/{id}/activity");
        var fired = App.Services.GetRequiredService<EventAlerts>().Fired();

        Assert.True(signedIn.IsSuccessStatusCode);
        Assert.True(signedOut.IsSuccessStatusCode);
        Assert.True(someoneElse.IsSuccessStatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, odd.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, stranger.StatusCode);
        Assert.Contains("Signed in", activity);
        Assert.Contains("Signed out", activity);
        Assert.Equal(@"CONTOSO\shop signed out of PC-SHOP", Assert.Single(fired).Title);
    }
}
