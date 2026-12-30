namespace RabbidLab.Server;

public sealed partial class Jobs
{
    private string? Problem(JobForm form)
    {
        var name = form.Name?.Trim() ?? "";
        if (name.Length == 0)
        {
            return "Name is required.";
        }

        if (name.Length > MaxName)
        {
            return $"Names can be up to {MaxName} characters.";
        }

        if (form.About?.Trim().Length > MaxAbout)
        {
            return $"The description can be up to {MaxAbout} characters.";
        }

        return StepsProblem(form)
            ?? ComputersProblem(form)
            ?? ReimageProblem(form)
            ?? RunsOn.Problem(form.If, form.IfText)
            ?? WhenProblem(form)
            ?? OptionsProblem(form);
    }

    private string? StepsProblem(JobForm form)
    {
        var steps = form.Steps ?? [];
        if (steps.Count == 0)
        {
            return "Add at least one step.";
        }

        if (steps.Count > MaxSteps)
        {
            return $"Jobs can have up to {MaxSteps} steps.";
        }

        return steps.Select(StepProblem).FirstOrDefault(problem => problem is not null);
    }

    private string? ComputersProblem(JobForm form)
    {
        if (form.All || form.Steps!.All(step => step.Kind == Scan))
        {
            return null;
        }

        if (form.Groups?.Any(id => groups.Find(id) is null) == true)
        {
            return "One of the groups no longer exists. Remove it from the job.";
        }

        var (inGroups, single) = On(form);
        if (single!.Count > MaxPicked)
        {
            return $"You can add up to {MaxPicked} computers one by one. Add a group for more.";
        }

        // by hand or turned off it can wait for its computers
        var runsByItself = form.When != JobSchedule.Manual && form.On != false;
        if (runsByItself && inGroups!.Count + single.Count == 0)
        {
            return "Add at least one computer or group.";
        }

        return null;
    }

    private static string? ReimageProblem(JobForm form)
    {
        var reimages = form.Steps!.Count(step => step.Kind == Reimage);
        if (reimages > 1)
        {
            return "A job can have one Reimage step.";
        }

        if (reimages == 1 && form.All && !RunsOn.Narrows(form.If))
        {
            return "Add the computers or groups to reimage. A job that reimages cannot run on every computer.";
        }

        return null;
    }

    /// <summary>what's wrong with a step, setups check theirs here too</summary>
    public string? StepProblem(JobPart step)
    {
        var pick = step.Pick?.Trim();
        switch (step.Kind)
        {
            case RunScript:
                return scripts.Find(pick) is { } script
                    ? ScriptOptions.Problem(script, step.Set)
                    : "Select a script for each Run a script step.";
            case Reimage:
                return ReimageStepProblem(pick, step);
            case Install:
                return apps.Find(pick) is null ? "Select a package for each Install software step." : null;
            case InstallGroup:
                return softwareGroups.Find(pick) is null ? "Select a software group for each Install a software group step." : null;
            case Message:
                return DeviceActions.MessageProblem(pick);
            case Scan:
                return ScanSteps.Problem(step.Scan);
            case Restart or Updates or Shutdown or GpUpdate or Wake or BitLocker or PowerPlan or RemoveApps:
                return null;
            default:
                return "One of the steps is not something a job can do.";
        }
    }

    private string? ReimageStepProblem(string? pick, JobPart step)
    {
        if (setups.Find(pick) is not { } setup)
        {
            return "Select a setup for the Reimage step.";
        }

        if (images.Find(setup.Image) is null)
        {
            return $"The setup {setup.Name} has no image to install. Select one on its page under Imaging.";
        }

        return ReimageStep.SettingsProblem(step.Set);
    }

    private string? WhenProblem(JobForm form)
    {
        var when = form.When ?? "";
        if (!JobSchedule.Whens.Contains(when))
        {
            return "Select when the job runs.";
        }

        var time = JobSchedule.Time(form.At);
        if (JobSchedule.HasTime(when) && time is null)
        {
            return "Enter the time as HH:mm, for example 02:00.";
        }

        var now = clock.GetLocalNow().DateTime;
        if (when == JobSchedule.Once)
        {
            if (JobSchedule.Day(form.Date) is not { } day)
            {
                return "Select the day it runs.";
            }

            if (day + time!.Value <= now)
            {
                return "Select a day and time that haven't passed.";
            }
        }

        if (when == JobSchedule.Monthly && !JobSchedule.IsMonthDay(form.MonthDay ?? ""))
        {
            return "Select the day of the month it runs.";
        }

        return JobSchedule.Repeats(when) ? EndsProblem(form, now) : null;
    }

    private static string? EndsProblem(JobForm form, DateTime now)
    {
        switch (form.Ends ?? JobSchedule.Never)
        {
            case JobSchedule.Never:
                return null;
            case JobSchedule.OnDate:
                return JobSchedule.Day(form.Until) >= now.Date ? null : "Select the last day it runs, today or later.";
            case JobSchedule.AfterRuns:
                return form.Times is >= 1 and <= 9999 ? null : "Enter how many times it runs, from 1 to 9,999.";
            default:
                return "Select when the job stops.";
        }
    }

    private static string? OptionsProblem(JobForm form)
    {
        var known = (form.Busy ?? Skip) is Skip or Queue
            && (form.Offline ?? Wait) is Wait or Skip
            && (form.Fails ?? Stop) is Stop or GoOn
            && Retries.Contains(form.Retry ?? 0);
        return known ? null : "Select what happens when something goes wrong.";
    }
}
