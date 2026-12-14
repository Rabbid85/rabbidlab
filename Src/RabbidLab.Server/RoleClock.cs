namespace RabbidLab.Server;

/// <summary>Access for a set time, kept by the server's clock. It wakes as each assignment ends: the end goes in the activity log once, and a job still waiting for a computer is taken back when whoever started it could no longer start it there.
/// What a person may do is decided on every request (Roles.Active), never here; this only writes down what happened and clears what was left waiting.</summary>
public sealed class RoleClock : BackgroundService
{
    /// <summary>The longest it sleeps without looking, so a clock set forward or back is noticed.</summary>
    private static readonly TimeSpan Longest = TimeSpan.FromMinutes(10);

    private readonly Roles roles;
    private readonly DeviceJobs jobs;
    private readonly ActivityLog log;
    private readonly TimeProvider clock;
    private readonly ILogger<RoleClock> said;
    private readonly SemaphoreSlim changed = new(0, 1);

    public RoleClock(Roles roles, DeviceJobs jobs, DeviceGroups groups, Clients clients, ActivityLog log, TimeProvider clock, ILogger<RoleClock> said)
    {
        (this.roles, this.jobs, this.log, this.clock, this.said) = (roles, jobs, log, clock, said);
        // Whoever started a waiting job is looked up as roles saw them then. A computer that is gone has nothing waiting for it (DeviceJobs.Forget).
        jobs.Still = (job, on) => job.Asker is not { } asker || job.Needs is not { } needs || clients.Find(on.Client) is not { } c
            || roles.Works(asker.Who(), needs, groups.Chain(c), DeviceGroups.Needs(needs));
        roles.Changed += () =>
        {
            try
            {
                changed.Release();
            }
            catch (SemaphoreFullException)
            {
                // Already told.
            }
        };
    }

    /// <summary>Writes down the assignments whose end has come, and takes back the waiting jobs nobody may start any more.</summary>
    public void Look()
    {
        foreach (var e in roles.CloseEnded())
        {
            var who = Roles.Words(e.Kind, e.Name, e.Display);
            log.Record(Product.Title, null, "access", "role.member.ended", $"{char.ToUpperInvariant(who[0])}{who[1..]} no longer has {e.Role}", "ok",
                e.Minutes is { } n ? $"It was given for {Roles.Span(n)} and ended by itself." : "It reached its end date and ended by itself.");
        }
        jobs.Recheck();
    }

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                Look();
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                said.LogWarning(e, "Noting the roles that ended failed");
            }
            var wait = roles.NextEnd() is { } next ? next - clock.GetUtcNow().UtcDateTime : Longest;
            wait = wait < TimeSpan.Zero ? TimeSpan.FromSeconds(1) : wait > Longest ? Longest : wait + TimeSpan.FromMilliseconds(50);
            // Until the next end, or sooner when a role or an assignment changes.
            using var both = CancellationTokenSource.CreateLinkedTokenSource(stop);
            var told = changed.WaitAsync(both.Token);
            await Task.WhenAny(told, Task.Delay(wait, clock, both.Token));
            both.Cancel();
            try
            {
                await told;
            }
            catch (OperationCanceledException)
            {
                // The time came first.
            }
        }
    }
}
