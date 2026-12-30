using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

/// <summary>The files of 1.1.586 and before, where workflows had steps and schedules and jobs could run a workflow, read by a server where only jobs have them (WorkflowJobs.cs).</summary>
public sealed class WorkflowJobsTests : IDisposable
{
    private readonly string data = Path.Combine(Path.GetTempPath(), "rabbidlab-tests", Guid.NewGuid().ToString("N"));
    private TestApp app;

    public WorkflowJobsTests()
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

    private T Get<T>() where T : notnull => app.Services.GetRequiredService<T>();

    private Job Named(string name) => Assert.Single(Get<Jobs>().All(), j => j.Name == name);

    private void Write(string file, string json)
    {
        File.WriteAllText(Path.Combine(data, file), json);
        File.Delete(Path.Combine(data, file + ".bak"));
    }

    // Starts the server again on what is in the folder.
    private void Again()
    {
        app.Dispose();
        app = new TestApp(data);
        _ = app.Services;
    }

    private const string Trigger = """{ "id": "w1", "name": "New computer", "on": true, "when": "approved", "days": [], "below": 10, "if": "name", "ifText": "SHOP-*", "groups": ["workstations"], "by": "admin", """;

    [Fact]
    public void A_workflow_s_own_steps_become_a_job_that_it_runs()
    {
        app.Dispose();
        Write("jobs.json", """{ "jobs": [ { "id": "j1", "name": "Tidy up", "steps": [ { "kind": "gpupdate" } ], "when": "hand" }, { "id": "j2", "name": "New computer", "steps": [ { "kind": "gpupdate" } ], "when": "hand" } ] }""");
        Write("workflows.json", $$"""
            { "workflows": [ {{Trigger}} "steps": [
                { "kind": "script", "script": "builtin-restart-service", "set": { "services": ["Spooler"], "action": ["Restart"] } }, { "kind": "install", "app": "builtin-git" },
                { "kind": "job", "job": "j1" }, { "kind": "updates" }, { "kind": "restart-if-needed" }, { "kind": "restart" } ] } ] }
            """);
        Again();

        var w = Assert.Single(Get<Workflows>().All());
        Assert.Equal(("w1", "New computer", true, "approved", "name", "SHOP-*"), (w.Id, w.Name, w.On, w.When, w.If, w.IfText));
        Assert.Equal(["workstations"], w.Groups!);
        Assert.Equal(["New computer (2)", "Tidy up", "New computer (3)"], Get<Workflows>().JobNames(w.Steps));
        var first = Named("New computer (2)");
        Assert.Equal((JobSchedule.Manual, true, "No computers"), (first.When, first.On, Get<Jobs>().Where(first)));
        Assert.Equal([(Jobs.RunScript, "builtin-restart-service"), (Jobs.Install, "builtin-git")], first.Steps.Select(s => (s.Kind, s.Pick!)));
        Assert.Equal(["Spooler"], first.Steps[0].Set!["services"]);
        Assert.Equal([(Jobs.Updates, null), (Jobs.Restart, Jobs.IfPending), (Jobs.Restart, Jobs.Always)], Named("New computer (3)").Steps.Select(s => (s.Kind, s.Pick)));

        // Nothing is left to do the next time.
        Again();
        Assert.Equal(4, Get<Jobs>().All().Count);
        Assert.Equal(3, Assert.Single(Get<Workflows>().All()).Steps.Count);
    }

    [Theory]
    [InlineData("[0,1,2,3,4,5,6]", "day", 1)]
    [InlineData("[1,2,3,4,5]", "weekdays", 1)]
    [InlineData("[2]", "week", 1)]
    [InlineData("[2,4]", "week", 2)]
    public void A_workflow_on_a_schedule_becomes_a_job_on_that_schedule(string days, string when, int many)
    {
        // never due while this runs, whatever time it is now
        var at = DateTime.Now.AddHours(2).ToString("HH:mm", CultureInfo.InvariantCulture);
        app.Dispose();
        Write("jobs.json", """{ "jobs": [ { "id": "j1", "name": "Tidy up", "steps": [ { "kind": "gpupdate" } ], "when": "hand" } ] }""");
        Write("workflows.json", $$"""
            { "workflows": [ { "id": "w1", "name": "Patch night", "on": true, "when": "schedule", "days": {{days}}, "time": "{{at}}", "if": "windows", "ifText": "Server", "groups": null, "lastSlot": "2026-12-22T{{at}}",
              "steps": [ { "kind": "updates" }, { "kind": "job", "job": "j1" } ] } ] }
            """);
        Again();

        Assert.Empty(Get<Workflows>().All());
        var jobs = Get<Jobs>().All().Where(j => j.Id != "j1").ToList();
        Assert.Equal(many, jobs.Count);
        Assert.Equal(many == 1 ? ["Patch night"] : ["Patch night (Thursday)", "Patch night (Tuesday)"], jobs.Select(j => j.Name));
        Assert.All(jobs, j =>
        {
            Assert.Equal((when, at, true, $"2026-12-22T{at}"), (j.When, j.At, j.On, j.LastSlot));
            Assert.Equal("All computers with Server in the OS name", Get<Jobs>().Where(j));
            Assert.Equal([Jobs.Updates, Jobs.GpUpdate], j.Steps.Select(s => s.Kind));
        });
        if (when == "week")
        {
            Assert.Equal(2, jobs[^1].Day);
        }
    }

    [Fact]
    public void Drafts_stay_drafts_and_nothing_turned_off_is_turned_on()
    {
        app.Dispose();
        Write("workflows.json", $$"""
            { "workflows": [
              {{Trigger}} "steps": [ { "kind": "updates" } ], "draft": { "name": "New shop computer", "when": "approved", "days": [], "if": "always", "steps": [ { "kind": "updates" } ] } },
              { "id": "w2", "name": "Nightly", "on": true, "when": "schedule", "days": [0], "time": "02:00", "if": "always", "steps": [ { "kind": "updates" } ],
                "draft": { "name": "On sign-on", "when": "online", "days": [], "if": "always", "steps": [ { "kind": "restart" } ] } },
              { "id": "w3", "name": "Not yet", "on": true, "unpublished": true, "when": "schedule", "days": [0], "time": "03:00", "if": "always", "steps": [ { "kind": "restart" } ] },
              { "id": "w4", "name": "Off", "on": false, "when": "schedule", "days": [0], "time": "04:00", "if": "always", "steps": [ { "kind": "restart" } ] } ] }
            """);
        Again();

        // A draft that only changed the name and the computers runs the same job.
        var first = Get<Workflows>().Find("w1")!;
        Assert.Equal((false, first.Steps[0].Job), (first.Unpublished, first.Draft!.Steps[0].Job));
        Assert.Equal(2, Workflows.Changes(first) - (first.Draft.Groups is null ? 1 : 0));
        // The published schedule is a job, and the draft that was to replace it is a workflow still to be published.
        Assert.True(Named("Nightly").On);
        var second = Get<Workflows>().Find("w2")!;
        Assert.Equal(("On sign-on", "online", true, null), (second.Name, second.When, second.Unpublished, second.Draft));
        Assert.Equal((false, false), (Named("Not yet").On, Named("Off").On));
    }

    [Fact]
    public void A_job_or_a_setup_that_ran_a_workflow_has_its_steps_instead()
    {
        app.Dispose();
        Write("workflows.json", $$"""
            { "workflows": [ {{Trigger}} "steps": [ { "kind": "updates" }, { "kind": "restart" } ] },
              { "id": "w2", "name": "Not yet", "on": true, "unpublished": true, "when": "approved", "days": [], "if": "always", "steps": [ { "kind": "restart" } ] } ] }
            """);
        Write("jobs.json", """
            { "jobs": [ { "id": "j1", "name": "Nightly", "steps": [ { "kind": "gpupdate" }, { "kind": "workflow", "pick": "w1" } ], "when": "day" },
              { "id": "j2", "name": "Waits", "steps": [ { "kind": "workflow", "pick": "w2" } ], "when": "day" }, { "id": "j3", "name": "Lost", "steps": [ { "kind": "workflow", "pick": "gone" } ], "when": "day" } ] }
            """);
        Write("imaging.json", """{ "blocks": [ { "id": "b1", "name": "Basics", "steps": [ { "kind": "workflow", "pick": "w1" }, { "kind": "gpupdate" } ] } ], "setups": [] }""");
        Again();

        Assert.Equal((true, "gpupdate updates restart"), (Named("Nightly").On, string.Join(' ', Named("Nightly").Steps.Select(s => s.Kind))));
        Assert.Equal((false, "restart"), (Named("Waits").On, string.Join(' ', Named("Waits").Steps.Select(s => s.Kind))));
        Assert.Equal((false, 0), (Named("Lost").On, Named("Lost").Steps.Count));
        Assert.Equal("updates restart gpupdate", string.Join(' ', Assert.Single(Get<SetupStore>().Blocks()).Steps.Select(s => s.Kind)));
    }

    [Fact]
    public async Task A_schedule_a_device_policy_kept_off_some_computers_stays_off_them()
    {
        var admin = await app.SignedIn();
        async Task<string> Computer(string computer, string os) =>
            (await (await app.CreateClient().PostAsJsonAsync("/api/clients/join", new { computer, os, version = "1.1.168" })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!;
        (await admin.PostAsJsonAsync("/api/clients/settings", new { approve = false })).EnsureSuccessStatusCode();
        await TestApp.Confirm(admin, "correct horse");
        await Computer("FS01", "Windows Server 2022 Standard");
        var pc = await Computer("SHOP-1", "Windows 11 Pro");
        var flow = await TestApp.Flow(admin, "Patch night", "restart", on: true, new { kind = "restart" });
        (await admin.PostAsJsonAsync("/api/devices/policies/servers", new { workflow = flow, runs = false })).EnsureSuccessStatusCode();
        Get<Clients>().Flush();
        app.Dispose();
        Write("jobs.json", """{ "jobs": [] }""");
        Write("workflows.json", $$"""{ "workflows": [ { "id": "{{flow}}", "name": "Patch night", "on": true, "when": "schedule", "days": [0], "time": "02:00", "if": "always", "steps": [ { "kind": "updates" } ] } ] }""");
        Again();

        var job = Named("Patch night");
        Assert.Empty(job.Groups!);
        Assert.Equal([pc], job.Clients!);
        Assert.Equal(["SHOP-1"], Get<Jobs>().Targets(job).Select(c => c.Computer));
        Assert.All(Get<DevicePolicies>().All(), p => Assert.Empty(p.NoWorkflows));
    }
}
