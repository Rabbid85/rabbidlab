using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

/// <summary>jobs on the nights the clocks change, and days of the month nobody can run on</summary>
public sealed class JobTimesTests : FolderTests
{
    // 2:00 AM becomes 3:00 AM on March 14, and 1:00 AM again on November 7
    private static readonly DateTimeOffset ClocksForward = new(2027, 3, 14, 7, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset ClocksBack = new(2027, 11, 7, 6, 0, 0, TimeSpan.Zero);

    private readonly NewYorkClock clock = new();

    [Theory]
    [InlineData(JobSchedule.Once, "02:30")]
    [InlineData(JobSchedule.Daily, "02:00")]
    [InlineData(JobSchedule.Daily, "02:59")]
    [InlineData(JobSchedule.Daily, "03:00")]
    [InlineData(JobSchedule.Daily, "01:58")]
    public void A_job_in_the_hour_the_clocks_skip_still_runs_once(string when, string at)
    {
        Assert.Equal(1, RunsBetween(ClocksForward.AddHours(-1), ClocksForward.AddHours(2), when, at, "2027-03-14"));
    }

    [Fact]
    public void A_job_that_repeats_runs_as_often_as_on_any_other_night_when_the_clocks_go_forward()
    {
        Assert.Equal(12, RunsBetween(ClocksForward.AddMinutes(-90), ClocksForward.AddMinutes(90), JobSchedule.Every15, null, null));
        Assert.Equal(3, RunsBetween(ClocksForward.AddMinutes(-90), ClocksForward.AddMinutes(90), JobSchedule.Hourly, null, null));
    }

    [Fact]
    public void A_job_in_the_hour_the_clocks_repeat_runs_once()
    {
        Assert.Equal(1, RunsBetween(ClocksBack.AddHours(-2), ClocksBack.AddHours(3), JobSchedule.Daily, "01:30", null));
    }

    [Theory]
    [InlineData("5", true)]
    [InlineData("28", true)]
    [InlineData("last", true)]
    [InlineData("05", false)]
    [InlineData("0", false)]
    [InlineData("29", false)]
    [InlineData("", false)]
    public void A_day_of_the_month_is_one_the_schedule_knows(string day, bool isFine) =>
        Assert.Equal(isFine, JobSchedule.IsMonthDay(day));

    private int RunsBetween(DateTimeOffset from, DateTimeOffset until, string when, string? at, string? date)
    {
        using var app = new TestApp(Data) { MoreSwaps = services => services.Swap<TimeProvider>(clock) };
        clock.Now = from;
        var form = new JobForm
        {
            Name = when,
            Steps = [new JobPart { Kind = Jobs.GpUpdate }],
            All = true,
            When = when,
            At = at,
            Date = date,
        };
        var (job, problem) = app.Services.GetRequiredService<Jobs>().Save(form, "tester");
        Assert.Null(problem);

        // twice a minute, same as the worker
        var runner = app.Services.GetRequiredService<JobRunner>();
        for (; clock.Now < until; clock.Now += TimeSpan.FromSeconds(30))
        {
            runner.Tick();
        }

        return app.Services.GetRequiredService<Jobs>().Find(job!.Id)!.Runs;
    }

    private sealed class NewYorkClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; }

        public override TimeZoneInfo LocalTimeZone { get; } = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
