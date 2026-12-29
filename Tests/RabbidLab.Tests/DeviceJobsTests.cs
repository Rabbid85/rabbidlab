using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

/// <summary>the jobs engine on its own, no web server in between</summary>
public sealed class DeviceJobsTests : IDisposable
{
    private readonly string data = Path.Combine(Path.GetTempPath(), "rabbidlab-jobs-" + Guid.NewGuid().ToString("N"));
    private readonly TestApp app;
    private readonly DeviceJobs jobs;

    public DeviceJobsTests()
    {
        Directory.CreateDirectory(data);
        app = new TestApp(data);
        jobs = app.Services.GetRequiredService<DeviceJobs>();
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
            // temp folder, Windows gets to it
        }
    }

    [Fact]
    public void A_job_still_waiting_is_not_cleaned_up_with_the_old_ones()
    {
        var waiting = Add("off");
        var finished = Add("on");
        Finish("on", finished);

        for (var i = 0; i < DeviceJobs.Keep; i++)
        {
            Finish("on", Add("on"));
        }

        Assert.True(jobs.Waits("off"));
        Assert.Equal(waiting.Id, Assert.Single(jobs.Take("off")).Id);
        Assert.False(jobs.Read(all => all.Any(job => job.Id == finished.Id)));
        Assert.Null(jobs.Output(finished.Id, "on"));
    }

    [Fact]
    public void Every_computer_gets_its_own_secret_and_nobody_else_sees_it()
    {
        var steps = new[] { new JobStep { Title = "Join", Text = $"join {DeviceJobs.SecretMark}" } };
        var secrets = new Dictionary<string, string> { ["one"] = "first", ["two"] = "second" };
        var wanted = new NewDeviceJob("admin", DeviceJobs.ByJob, "Join", steps, TimeSpan.FromHours(1)) { Secrets = secrets };
        var job = jobs.Add(wanted, [Computer("one"), Computer("two")]);

        Assert.Equal("join first", jobs.Take("one")[0].Steps[0].Text);
        Assert.Equal("join second", jobs.Take("two")[0].Steps[0].Text);
        Assert.Equal($"join {DeviceJobs.SecretMark}", job.Steps[0].Text);
        Assert.All(job.Targets, target => Assert.Null(target.Secret));
    }

    [Theory]
    [InlineData(1, 0, "One failed with exit code 1.")]
    [InlineData(1, 5, "One failed with exit code 1. 1 more step failed too.")]
    [InlineData(0, 0, null)]
    public void The_problem_says_which_step_failed(int first, int second, string? problem)
    {
        var steps = new[] { new JobStep { Title = "One" }, new JobStep { Title = "Two" } };
        var job = jobs.Add(new NewDeviceJob("admin", DeviceJobs.Script, "Both", steps, TimeSpan.FromHours(1)), [Computer("on")]);
        jobs.Take("on");

        jobs.Finish("on", new JobReport(job.Id, Steps: [new StepReport(first), new StepReport(second)]));

        Assert.Equal(problem, job.Targets[0].Problem);
        Assert.Equal(problem is null ? DeviceJobs.Done : DeviceJobs.Failed, job.Targets[0].State);
    }

    private static RabbidLab.Server.Client Computer(string id) => new() { Id = id, Computer = id.ToUpperInvariant() };

    private DeviceJob Add(string client) =>
        jobs.Add(new NewDeviceJob("admin", DeviceJobs.Script, "Test", [new JobStep { Title = "Test" }], TimeSpan.FromHours(1)), [Computer(client)]);

    private void Finish(string client, DeviceJob job)
    {
        jobs.Take(client);
        jobs.Finish(client, new JobReport(job.Id, Steps: [new StepReport(0, "ok")]));
    }
}
