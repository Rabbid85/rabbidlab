using System.Globalization;
using System.Net;

namespace RabbidLab.Server;

// the steps that change the account itself
public sealed partial class PersonStepRunner
{
    // what active directory takes for a description
    private const int LongestDescription = 1024;

    private static UserEdit EditOnly(
        string? description = null,
        string? office = null,
        string? title = null,
        string? department = null,
        string? company = null,
        string? manager = null) =>
        new(null, null, null, description, office, null, null, title, department, company, manager);

    private async Task<StepResult> Create(PlanStep step, PersonRun run, CancellationToken stop)
    {
        var template = run.Value(step, "template") is { Length: > 0 } name ? await Person(run, name, stop) : null;

        // it can fail after the account is there, a retry goes on from that
        string? warning = null;
        if (await MadeBefore(run, stop) is not { } user)
        {
            (user, warning) = await CreateAccount(step, run, template, stop);
        }

        run.Plan.User = user.Username;
        run.Plan.Name = user.Name ?? user.Username;
        run.Plan.Dn = user.Dn;
        run.Plan.Sid = user.More?.Sid;
        run.Stage.Created = true;
        run.Values["Logon name"] = run.Plan.User;
        run.Values["Name"] = run.Plan.Name;

        if (template is not null && (template.Department ?? template.Company ?? template.Office) is not null)
        {
            var copied = EditOnly(office: template.Office, department: template.Department, company: template.Company);
            var change = Edited(user.Username, "Copied from the template user");
            await Change(step, run, change, () => actions.Edit(user.Username, copied, stop));
        }

        var withGroups = template is null ? "" : $", with the groups of {template.Name}";
        var andWarning = warning is null ? "" : $" {warning}";
        return StepResult.Done($"Created {user.Name} ({user.Username}) in {user.Where}{withGroups}. "
            + $"The password is random and must be changed at next sign-in.{andWarning}");
    }

    private async Task<AdUser?> MadeBefore(PersonRun run, CancellationToken stop)
    {
        if (!run.Stage.Created || run.Plan.User is not { } username)
        {
            return null;
        }

        try
        {
            return await Person(run, username, stop);
        }
        catch (ToolProblem e) when (e.Status == StatusCodes.Status404NotFound)
        {
            // undone since, so make it again
            return null;
        }
    }

    private Task<(AdUser User, string? Warning)> CreateAccount(PlanStep step, PersonRun run, AdUser? template, CancellationToken stop)
    {
        var name = run.Value(step, "name");
        var logon = run.Value(step, "logon").Replace(" ", "").ToLowerInvariant();
        var names = name.Split(' ', 2);
        var ou = run.Value(step, "ou");
        if (ou.Length == 0 && template is not null)
        {
            ou = Ldap.Parent(template.Dn);
        }

        var join = (template?.Groups ?? [])
            .Concat(tools.State()?.NewUserGroups ?? [])
            .Select(group => group.Dn)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var form = new NewAdUser(
            First: names[0],
            Last: names.Length > 1 ? names[1] : "",
            Display: name,
            Username: logon,
            Ou: ou.Length > 0 ? ou : null,
            Password: null,
            MustChange: true,
            Enabled: true,
            NeverExpires: false,
            Description: null,
            Email: null,
            Title: template?.Title,
            Groups: join);
        return Change(
            step,
            run,
            () => tools.Create(form, Passwords.Make(), stop),
            _ => Record(run, new LogLine("ad.create", $"Created the AD user {logon}")));
    }

    private async Task<StepResult> Enable(PlanStep step, PersonRun run, bool isOn, CancellationToken stop)
    {
        var user = run.User;
        var line = isOn ? new LogLine("ad.enable", $"Enabled {user}") : new LogLine("ad.disable", $"Disabled {user}");
        await Change(step, run, line, () => tools.Enable(user, isOn, stop));
        return StepResult.Done(isOn ? "The account is enabled." : "The account is disabled.");
    }

    private async Task<StepResult> ResetPassword(PlanStep step, PersonRun run, CancellationToken stop)
    {
        var user = run.User;
        var mustChange = PersonSteps.MustChange(step);
        var line = new LogLine("ad.password", $"Reset the password for {user}", mustChange ? "Must change at next sign-in" : null);
        await Change(step, run, line, () => tools.Password(user, Passwords.Make(), mustChange, stop));
        return StepResult.Done("The password was reset to a random value that was not shown or kept"
            + (mustChange ? ", and must be changed at next sign-in." : "."));
    }

    private async Task<StepResult> SetExpiry(PlanStep step, PersonRun run, CancellationToken stop)
    {
        var user = run.User;
        var typed = run.Value(step, "date");
        if (!DateOnly.TryParse(typed, CultureInfo.InvariantCulture, out var day))
        {
            throw new ToolProblem($"“{typed}” is not a date. Use a date field, or a date such as 2026-12-31.");
        }

        var line = new LogLine("ad.expiry", $"Set {user}'s account to expire at the end of {day:yyyy-MM-dd}");
        await Change(step, run, line, () => actions.SetExpiry(user, day, stop));
        return StepResult.Done($"The account expires at the end of {day.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture)}.");
    }

    private async Task<StepResult> Delete(PlanStep step, PersonRun run, CancellationToken stop)
    {
        var user = run.User;
        await Change(step, run, new LogLine("ad.delete", $"Deleted the AD user {user}"), () => tools.Delete(user, stop));
        return StepResult.Done("The account was deleted. It can be restored from the Recycle Bin.");
    }

    private async Task<StepResult> SetProperties(PlanStep step, PersonRun run, CancellationToken stop)
    {
        // null leaves it alone, an empty one would clear it
        string? Filled(string key) => run.Value(step, key) is { Length: > 0 } value ? value : null;

        var user = run.User;
        var edit = EditOnly(
            office: Filled("office"),
            title: Filled("title"),
            department: Filled("department"),
            company: Filled("company"));
        if (edit == EditOnly())
        {
            return StepResult.Skipped("Nothing was filled in.");
        }

        await Change(step, run, Edited(user), () => actions.Edit(user, edit, stop));
        return StepResult.Done("The properties are set.");
    }

    private async Task<StepResult> SetManager(PlanStep step, PersonRun run, CancellationToken stop)
    {
        var user = run.User;
        if (run.Value(step, "manager") is not { Length: > 0 } wanted)
        {
            await Change(step, run, Edited(user, "Cleared the manager"), () => actions.Edit(user, EditOnly(manager: ""), stop));
            return StepResult.Done("The manager is cleared.");
        }

        var (dn, name) = await Who(run, wanted, stop);
        await Change(step, run, Edited(user, $"Manager set to {name}"), () => actions.Edit(user, EditOnly(manager: dn), stop));
        return StepResult.Done($"The manager is {name}.");
    }

    private async Task<StepResult> MoveReports(PlanStep step, PersonRun run, CancellationToken stop)
    {
        var user = await Person(run, run.User, stop);
        var reports = await Read(run.Runner, () => directory.Reports(user.Dn, stop));
        List<string> moved = [];
        var newManager = "";
        if (run.Value(step, "to") is { Length: > 0 } wanted)
        {
            (var dn, newManager) = await Who(run, wanted, stop);
            foreach (var report in reports.Where(report => report.Username is not null && !IsSame(report.Dn, dn)))
            {
                var line = Edited(report.Username!, $"Manager set to {newManager}");
                await Change(step, run, line, () => actions.Edit(report.Username!, EditOnly(manager: dn), stop));
                moved.Add(report.Name);
            }
        }

        var hadManager = user.ManagerDn is { Length: > 0 };
        if (hadManager)
        {
            var line = Edited(run.User, "Cleared the manager");
            await Change(step, run, line, () => actions.Edit(run.User, EditOnly(manager: ""), stop));
        }

        if (moved.Count > 0)
        {
            var verb = moved.Count == 1 ? "reports" : "report";
            return StepResult.Done($"{string.Join(", ", moved)} now {verb} to {newManager}.");
        }

        if (!hadManager)
        {
            return StepResult.Skipped("There was no manager to clear and no direct reports to move.");
        }

        return StepResult.Done(reports.Count == 0
            ? "The manager is cleared. There were no direct reports to move."
            : "The manager is cleared. The direct reports still report to them.");
    }

    private async Task<StepResult> ClearContact(PlanStep step, PersonRun run, CancellationToken stop)
    {
        var user = run.User;
        var cleared = await Change(step, run, () => directory.ClearContact(user, stop), fields =>
        {
            if (fields.Count > 0)
            {
                Record(run, Edited(user, $"Cleared {string.Join(", ", fields)}"));
            }
        });
        return cleared.Count > 0
            ? StepResult.Done($"Cleared the {string.Join(", ", cleared)}.")
            : StepResult.Skipped("No phone number, mobile number or office was set.");
    }

    private async Task<StepResult> Hide(PlanStep step, PersonRun run, CancellationToken stop)
    {
        var user = run.User;
        var isHidden = await Change(step, run, () => directory.HideFromAddressLists(user, stop), isHidden =>
        {
            if (isHidden)
            {
                Record(run, Edited(user, "Hid from address lists"));
            }
        });
        return isHidden
            ? StepResult.Done("Hidden from address lists.")
            : StepResult.Skipped("This domain has no Exchange attributes, so there are no address lists to hide from.");
    }

    private async Task<StepResult> AddNote(PlanStep step, PersonRun run, CancellationToken stop)
    {
        var text = run.Value(step, "text");
        if (text.Length == 0)
        {
            return StepResult.Skipped("No note was entered.");
        }

        var user = await Person(run, run.User, stop);
        var description = $"{text} {user.Description}".Trim();
        if (description.Length > LongestDescription)
        {
            description = description[..LongestDescription];
        }

        var line = Edited(run.User, "Added a note to the description");
        await Change(step, run, line, () => actions.Edit(run.User, EditOnly(description: description), stop));
        if (user.More?.Sid is { } sid)
        {
            notes.Add($"ad:{sid}", WebUtility.HtmlEncode(text), run.Runner.Name);
        }
        return StepResult.Done($"Added “{text}” to the description and the Notes tab.");
    }

    private async Task<StepResult> Move(PlanStep step, PersonRun run, CancellationToken stop)
    {
        var user = run.User;
        var ou = run.Value(step, "ou");
        if (ou.Length == 0)
        {
            throw new ToolProblem("No OU was selected to move to.");
        }

        var where = await Change(
            step,
            run,
            () => actions.Move(user, ou, stop),
            _ => Record(run, new LogLine("ad.move", $"Moved {user}")));
        return StepResult.Done($"Moved to {where}.");
    }

    private async Task<StepResult> AddToGroups(PlanStep step, PersonRun run, CancellationToken stop)
    {
        var user = run.User;
        var add = PersonSteps.Lines(run.Value(step, "groups"));
        var names = string.Join(", ", add.Select(Ldap.Name));
        var warning = await Change(
            step,
            run,
            () => tools.ChangeGroups(user, add, [], stop),
            warning => RecordGroups(run, $"added to {names}", warning));
        return warning is null ? StepResult.Done($"Added to {names}.") : StepResult.Failed(warning);
    }

    private async Task<StepResult> RemoveFromGroups(PlanStep step, PersonRun run, CancellationToken stop)
    {
        var user = await Person(run, run.User, stop);
        var keep = PersonSteps.Lines(run.Value(step, "keep"));
        var leave = user.Groups.Where(group => !keep.Contains(group.Dn, StringComparer.OrdinalIgnoreCase)).ToList();
        if (leave.Count == 0)
        {
            return StepResult.Skipped(keep.Length > 0
                ? "Only the groups to keep were left."
                : $"{run.Plan.Name} is in no groups other than the primary group.");
        }

        var names = string.Join(", ", leave.Select(group => group.Name));
        var warning = await Change(
            step,
            run,
            () => tools.ChangeGroups(run.User, [], [.. leave.Select(group => group.Dn)], stop),
            warning => RecordGroups(run, $"removed from {names}", warning));
        return warning is null
            ? StepResult.Done($"Removed from {PlainText.Count(leave.Count, "group", "groups")}: {names}.")
            : StepResult.Failed(warning);
    }

    private void RecordGroups(PersonRun run, string what, string? warning)
    {
        var title = $"Changed group membership for {run.User}: {what}";
        Record(run, new LogLine("ad.groups", title, warning, warning is null ? "ok" : "warning"));
    }

    private static bool IsSame(string left, string right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
}
