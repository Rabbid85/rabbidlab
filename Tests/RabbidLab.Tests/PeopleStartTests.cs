using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

/// <summary>The files of 1.1.587 and before, where workflows for people had steps and offboarding was apart, read by a server where both are jobs and workflows (PeopleStart.cs).</summary>
public sealed class PeopleStartTests : IDisposable
{
    private readonly string data = Path.Combine(Path.GetTempPath(), "rabbidlab-tests", Guid.NewGuid().ToString("N"));
    private TestApp? app;

    public void Dispose()
    {
        app?.Dispose();
        try
        {
            Directory.Delete(data, recursive: true);
        }
        catch (IOException)
        {
            // Left for the temp folder's own cleanup.
        }
    }

    private PersonJobs Jobs => app!.Services.GetRequiredService<PersonJobs>();

    private PersonPlans Plans => app!.Services.GetRequiredService<PersonPlans>();

    private void Start(params (string File, string Json)[] files)
    {
        app?.Dispose();
        Directory.CreateDirectory(data);
        foreach (var (file, json) in files)
        {
            File.WriteAllText(Path.Combine(data, file), json);
        }
        app = new TestApp(data);
        _ = app.Services;
    }

    private const string Flows = """
        { "flows": [
            { "id": "f1", "name": "New starter", "on": true, "fields": [ { "label": "First name", "kind": "text", "required": true } ], "by": "admin", "changed": "2026-11-01T10:00:00Z",
              "steps": [ { "kind": "create", "values": { "name": "{First name} Kim", "logon": "{First name}" } }, { "kind": "enable", "values": {} } ],
              "runs": [ { "id": "r1", "at": "2026-12-01T10:00:00Z", "by": "admin", "user": "alex", "userName": "Alex Kim", "state": "failed", "created": true, "changes": [ "c1" ], "resolved": "admin",
                "steps": [ { "kind": "create", "label": "Create user", "state": "done", "detail": "Created Alex Kim." }, { "kind": "enable", "label": "Enable the account", "state": "failed", "detail": "No." } ] } ] },
            { "id": "f2", "name": "Suspend", "on": false, "steps": [ { "kind": "disable", "values": {} } ] } ],
          "planned": [
            { "id": "p1", "flow": "f1", "flowName": "New starter", "name": "Sam Lee", "values": { "First name": "Sam" }, "when": "2027-01-05T14:00:00Z", "by": { "source": "local", "username": "admin", "name": "admin" }, "made": "2026-12-20T10:00:00Z", "state": "scheduled" },
            { "id": "p2", "flow": "f2", "flowName": "Suspend", "user": "jreyes", "name": "Jordan Reyes", "when": "2027-01-06T14:00:00Z", "by": { "source": "local", "username": "admin", "name": "admin" }, "made": "2026-12-20T10:00:00Z", "state": "scheduled" } ] }
        """;

    private const string Offboarding = """
        { "moveTo": "OU=Gone,DC=contoso,DC=com", "archiveTo": "\\\\FS01\\Archive$", "plans": [ { "username": "pat", "name": "Pat Primary", "dn": "CN=Pat Primary,OU=Lab,DC=contoso,DC=com", "lastDay": "2026-12-20T22:00:00Z", "days2": 7, "days3": 90,
            "by": { "source": "local", "username": "admin", "name": "admin" }, "saved": "2026-12-18T10:00:00Z", "archived": null,
            "options": { "disable": true, "manager": true, "reportsTo": "CN=Boss,DC=contoso,DC=com", "keep": [ "CN=Alumni,DC=contoso,DC=com" ], "moveTo": "OU=Gone,DC=contoso,DC=com" },
            "stages": [
                { "n": 1, "at": "2026-12-20T22:00:00Z", "state": "done", "ran": "2026-12-20T22:00:10Z", "ranBy": "admin", "steps": [ "disable", "manager" ], "results": [ { "key": "disable", "state": "done", "detail": "The account is disabled." }, { "key": "manager", "state": "done", "detail": "Cleared." } ] },
                { "n": 2, "at": "2026-12-27T22:00:00Z", "state": "scheduled", "steps": [ "groups", "move" ], "results": [] },
                { "n": 3, "at": "2027-03-20T22:00:00Z", "state": "scheduled", "steps": [ "delete" ], "results": [] } ] } ] }
        """;

    [Fact]
    public void A_new_server_starts_with_a_workflow_for_a_new_user_and_one_for_someone_leaving()
    {
        Start();

        Assert.Equal([("offboard", PersonJobs.Last, 3), ("onboard", PersonJobs.First, 1)], Jobs.Flows().Select(w => (w.Id, w.When, w.Jobs.Count)));
        // Each can be opened in its editor and saved as it is.
        foreach (var j in Jobs.Jobs())
        {
            Assert.Null(Jobs.SaveJob(new PersonJobForm(j.Id, j.Name, j.About, j.Fields, j.Steps, j.Goon), "admin").Problem);
        }
        foreach (var w in Jobs.Flows())
        {
            Assert.Null(Jobs.SaveFlow(new PersonFlowForm(w.Id, w.Name, w.About, w.On, w.When, w.Jobs), "admin").Problem);
        }
    }

    [Fact]
    public void A_workflow_s_steps_become_a_job_and_its_runs_and_dates_come_along()
    {
        Start(("people-workflows.json", Flows));

        var (starter, suspend) = (Jobs.Flow("f1")!, Jobs.Flow("f2")!); // an alert knows a workflow by its id
        Assert.Equal((PersonJobs.First, true, PersonJobs.Hand, false), (starter.When, starter.On, suspend.When, suspend.On));
        var job = Jobs.Job(starter.Jobs.Single().Job)!;
        Assert.Equal(("New starter", "First name", false), (job.Name, job.Fields.Single().Label, job.Goon));
        Assert.Equal(["create", "enable"], job.Steps.Select(s => s.Kind));
        Assert.DoesNotContain(Jobs.Flows(), w => w.Id == "onboard"); // there is one already

        var ran = Plans.Find("r1")!.Stages.Single();
        Assert.Equal((PersonPlans.Failed, "admin", true), (ran.State, ran.Resolved, ran.Created));
        Assert.Equal(["done", "failed"], ran.Steps.Select(s => s.State));
        Assert.Equal(["c1"], ran.Changes);
        var waits = Plans.Find("p1")!;
        Assert.Equal((PersonPlans.Scheduled, "Sam", 2), (waits.Next()!.State, waits.Values["First name"], waits.Next()!.Steps.Count));
        Assert.Equal("The workflow Suspend was deleted or disabled.", Plans.Find("p2")!.Next()!.Problem); // as it would have ended on its date
    }

    [Fact]
    public void An_offboarding_under_way_goes_on_where_it_was()
    {
        Start(("offboarding.json", Offboarding));

        var pat = Plans.Leaving("pat")!;
        Assert.Equal([PersonPlans.Done, PersonPlans.Scheduled, PersonPlans.Scheduled], pat.Stages.Select(s => s.State));
        Assert.Equal([0, 7, 90], pat.Stages.Select(s => s.Days));
        var next = pat.Next()!;
        Assert.Equal("Remove access", next.Name);
        Assert.Equal(["ungroup", "move"], next.Steps.Where(s => !s.Off).Select(s => s.Kind));
        Assert.Equal("CN=Alumni,DC=contoso,DC=com", next.Steps[0].Values["keep"]);
        Assert.Equal("OU=Gone,DC=contoso,DC=com", next.Steps[1].Values["ou"]);
        Assert.Equal("CN=Boss,DC=contoso,DC=com", pat.Stages[0].Steps.Single(s => s.Kind == "reports").Values["to"]);
        Assert.Equal(("OU=Gone,DC=contoso,DC=com", @"\\FS01\Archive$"), Plans.Used());
    }

    [Fact]
    public void It_happens_once()
    {
        Start(("people-workflows.json", Flows));
        Jobs.DeleteFlow("f1");

        Start();

        Assert.Null(Jobs.Flow("f1"));
        Assert.Equal(["f2", "offboard"], Jobs.Flows().Select(w => w.Id));
    }
}
