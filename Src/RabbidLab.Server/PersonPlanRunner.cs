using RabbidLab.Shared;

namespace RabbidLab.Server;

/// <summary>runs what's due for people, one job at a time, as whoever scheduled it</summary>
public sealed class PersonPlanRunner(
    PersonPlans plans,
    PersonStepRunner steps,
    PersonPlanView view,
    PlanTimes times,
    Roles roles,
    IDirectoryTools tools,
    IOffboardDirectory directory,
    IPersonMail mail,
    ActivityLog log,
    ILogger<PersonPlanRunner> logger)
{
    private readonly SemaphoreSlim oneAtATime = new(1, 1);

    /// <summary>how many ran</summary>
    public async Task<int> Tick(CancellationToken stop)
    {
        var ran = 0;
        foreach (var plan in plans.Waiting())
        {
            try
            {
                ran += await RunIfDue(plan, stop) ? 1 : 0;
            }
            catch (Exception e) when (!stop.IsCancellationRequested)
            {
                // the others still have to run
                logger.LogWarning(e, "What is due for {User} could not be run", plan.UserOrName);
            }
        }
        return ran;
    }

    private async Task<bool> RunIfDue(PersonPlan plan, CancellationToken stop)
    {
        var next = plan.Next()!;
        if (next.At <= times.Now)
        {
            return await Run(plan.Id, new PlanRunner(plan.By.Who(), plan.By.Name, null), stop) is not null;
        }

        var left = next.At - times.Now;
        if (plan.Leaving && !next.Reminded && left <= TimeSpan.FromDays(1) && left > TimeSpan.FromMinutes(30))
        {
            await Remind(plan, next, stop);
        }
        return false;
    }

    /// <summary>the next job, or what's left of it when it failed. Null when there's nothing to run</summary>
    public async Task<PlanStage?> Run(string id, PlanRunner runner, CancellationToken stop)
    {
        await oneAtATime.WaitAsync(stop);
        try
        {
            if (plans.Find(id) is not { } plan || plan.Next() is not { State: not PersonPlans.Running } stage)
            {
                return null;
            }

            var isRetry = stage.State == PersonPlans.Failed;
            await RunStage(plan, stage, runner, stop);
            LogRun(plan, stage, runner, isRetry);
            return stage;
        }
        finally
        {
            oneAtATime.Release();
        }
    }

    private async Task RunStage(PersonPlan plan, PlanStage stage, PlanRunner runner, CancellationToken stop)
    {
        stage.State = PersonPlans.Running;
        stage.Problem = null;
        stage.Ran = times.Now;
        stage.RanBy = runner.Name;
        plans.Store(plan, stage);

        var left = stage.StepsLeft.ToList();
        foreach (var step in left)
        {
            step.State = "";
            step.Detail = "";
        }

        var allowed = roles.Allowed(runner.Who);
        stage.Problem = NotAllowed(stage, left, allowed, runner) ?? await ReadPerson(plan, runner, stop);
        if (stage.Problem is null)
        {
            await RunSteps(new PersonRun(plan, stage, view.Values(plan), runner), left, allowed, stop);
        }

        stage.State = stage.Problem is null && stage.Wrong is null ? PersonPlans.Done : PersonPlans.Failed;
        stage.Ran = times.Now;
        plans.Store(plan, stage);
    }

    private async Task RunSteps(PersonRun run, List<PlanStep> left, IReadOnlySet<string> allowed, CancellationToken stop)
    {
        foreach (var step in left)
        {
            var result = IsAllowed(step, allowed) ? await steps.Run(step, run, stop) : StepResult.Failed(LostPermission(step, run.Runner));
            step.State = result.State;
            step.Detail = result.Detail;
            plans.Store(run.Plan, run.Stage);

            if (step.State == PersonPlans.Failed && !run.Stage.Goon)
            {
                return;
            }
        }
    }

    // no point in doing half of a job that stops at the first failure
    private static string? NotAllowed(PlanStage stage, List<PlanStep> left, IReadOnlySet<string> allowed, PlanRunner runner)
    {
        var refused = stage.Goon ? null : left.Find(step => !IsAllowed(step, allowed));
        return refused is null ? null : LostPermission(refused, runner);
    }

    private static bool IsAllowed(PlanStep step, IReadOnlySet<string> allowed) => allowed.Contains(PersonSteps.Of(step.Kind).Permission);

    private static string LostPermission(PlanStep step, PlanRunner runner) =>
        $"{runner.Name} no longer has the {Permissions.NameOf(PersonSteps.Of(step.Kind).Permission)} permission.";

    // looked up before a step clears the manager, a later job might still email them
    private async Task<string?> ReadPerson(PersonPlan plan, PlanRunner runner, CancellationToken stop)
    {
        if (plan.User is not { } username)
        {
            return null;
        }

        AdUser user;
        try
        {
            user = await steps.Read(runner, () => tools.User(username, stop));
        }
        catch (Exception) when (!stop.IsCancellationRequested)
        {
            // gone, or no domain controller answers. Every step says so itself
            return null;
        }

        // somebody new got the logon name while this was waiting
        if (plan.Sid is { } sid && user.More?.Sid is { } sidNow && sidNow != sid)
        {
            return $"{username} is a different account now than when this was scheduled, so nothing was changed. "
                + "Cancel this, or run it again on the right user.";
        }

        plan.Name = user.Name ?? user.Username;
        plan.Dn = user.Dn;
        plan.Sid = user.More?.Sid ?? plan.Sid;
        var asksForManager = plan.Values.Keys.Any(field => field.Equals("Manager", StringComparison.OrdinalIgnoreCase));
        if (user.ManagerDn is { Length: > 0 } manager && !asksForManager)
        {
            plan.Values["Manager"] = manager;
        }
        return null;
    }

    private void LogRun(PersonPlan plan, PlanStage stage, PlanRunner runner, bool isRetry)
    {
        var isDone = stage.State == PersonPlans.Done;
        var detail = plan.Flow.Length > 0 ? $"Part of {plan.FlowName}." : null;
        if (!isDone)
        {
            var failed = stage.Steps.Where(step => step.State == PersonPlans.Failed);
            detail = stage.Problem ?? string.Join(" ", failed.Select(step => $"{PersonSteps.Of(step.Kind).Label}: {step.Detail}"));
        }

        var title = $"{(isRetry ? "Retried" : "Ran")} {stage.Name} for {plan.UserOrName}";
        log.Record(runner.Name, runner.Address, "users", "ad.workflow.run", title, isDone ? "ok" : "failed", detail);
    }

    // the day before, to whoever scheduled it. Only ad accounts have an address we can look up
    private async Task Remind(PersonPlan plan, PlanStage stage, CancellationToken stop)
    {
        stage.Reminded = true;
        plans.Store(plan, stage);
        if (plan.By.Source != SignIn.Directory)
        {
            return;
        }

        var runner = new PlanRunner(plan.By.Who(), plan.By.Name, null);
        if (await steps.Read(runner, () => directory.MailOf(plan.By.Username, stop)) is not { } address)
        {
            return;
        }

        var problem = await mail.Send(address, ReminderOf(plan, stage), stop);
        if (problem is not null)
        {
            logger.LogWarning("The offboarding reminder for {User} could not be emailed: {Why}", plan.User, problem);
        }
    }

    private MailNote ReminderOf(PersonPlan plan, PlanStage stage)
    {
        var values = view.Values(plan);
        var todo = stage.ActiveSteps.Select(step => PersonSteps.Sentence(step, values));
        return new MailNote($"Offboarding tomorrow: {stage.Name} for {plan.Name}", "warn",
        [
            ("User", $"{plan.Name} ({plan.User})"),
            ("When", times.Long(stage.At)),
            ("Steps", string.Join("; ", todo)),
            ("Edit or cancel", "Open Active Directory > Users, select the user, then the Offboarding tab to edit or cancel it."),
        ]);
    }
}

/// <summary>looks every 30 seconds</summary>
public sealed class PersonPlanWorker(PersonPlans plans, PersonPlanRunner runner, TimeProvider clock, ILogger<PersonPlanWorker> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        plans.Recover();
        while (!stop.IsCancellationRequested)
        {
            await Task.Delay(TimeSpan.FromSeconds(30), clock, stop);
            try
            {
                await runner.Tick(stop);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                logger.LogWarning(e, "The jobs for people that are due could not be run");
            }
        }
    }
}
