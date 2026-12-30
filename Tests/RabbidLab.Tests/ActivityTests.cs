using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed class ActivityTests : AppTests
{
    [Fact]
    public async Task The_log_is_narrowed_on_the_server_and_handed_back_a_page_at_a_time()
    {
        var client = await App.SignedIn();
        var log = App.Services.GetRequiredService<ActivityLog>();
        for (var i = 0; i < 60; i++)
        {
            log.Record("jsmith", "10.0.3.9", "clients", "client.approve", $"Let DESKTOP-{i:00} into Devices", "ok");
        }

        log.Record("lbrooks", null, "users", "ad.password", "Set a new password for Priya Raman", "ok");
        log.Record("admin", "10.0.3.120", "sign-in", "signin.failed", "Sign-in failed", "failed");

        var seats = await Find(client, "kind=seats&count=50");
        var priya = await Find(client, "q=priya");
        var lbrooks = await Find(client, "by=lbrooks");
        var problems = await Find(client, "problems=true");
        var later = await Find(client, $"since={Uri.EscapeDataString(DateTime.UtcNow.AddMinutes(5).ToString("o"))}");

        Assert.Equal((50, 60), (seats.Items("entries").Count, seats.Number("total")));
        Assert.Equal("Let DESKTOP-59 into Devices", seats.GetProperty("entries")[0].Text("title")); // newest first
        Assert.Equal(1, priya.Number("total"));
        Assert.Equal("Set a new password for Priya Raman", lbrooks.GetProperty("entries")[0].Text("title"));
        Assert.Equal((1, 1), (problems.Number("total"), problems.Number("problems")));
        Assert.Equal(0, later.Number("total"));
        Assert.Contains("jsmith", seats.Items("people").Select(p => p.GetString()));
    }

    [Fact]
    public async Task Export_is_a_CSV_with_formulas_kept_out()
    {
        var client = await App.SignedIn();
        App.Services.GetRequiredService<ActivityLog>().Record(
            "=cmd|' /C calc'!A0",
            null,
            "links",
            "link.add",
            "Added the link \"Grafana\", for dashboards",
            "ok");

        var csv = await client.GetStringAsync("/api/activity/export?kind=lab");

        Assert.StartsWith("Time (UTC),User,From,Area,Action,Result,Details", csv.TrimStart('﻿'));
        Assert.Contains("'=cmd", csv);
        Assert.Contains("\"Added the link \"\"Grafana\"\", for dashboards\"", csv);
    }

    private static async Task<JsonElement> Find(HttpClient client, string query) =>
        await client.GetJson($"/api/activity/find?{query}");
}
