namespace RabbidLab.Server;

public sealed partial class JobRunner
{
    /// <summary>the old client is back after this long, so it never reached the imaging tool</summary>
    public static readonly TimeSpan CameBack = TimeSpan.FromMinutes(5);

    private bool StepReimage(JobRun run)
    {
        if (run.Steps[run.At].Device is not null)
        {
            return HearFromReimage(run);
        }

        return !JustRestarted(run) && SendReimage(run);
    }

    private bool SendReimage(JobRun run)
    {
        var step = run.Steps[run.At];
        var part = run.Parts[run.At];
        var (computers, leftAlone) = WhoToReimage(run);
        run.OffOn = [.. run.OffOn, .. leftAlone.Select(skipped => skipped.Client)];

        var setup = setups.Find(part.Pick);
        var image = images.Find(setup?.Image);
        var boot = media.Ready(null);
        var whyLeftAlone = string.Join(". ", leftAlone.Take(3).Select(skipped => skipped.Why));
        var problem = ImageProblem(setup, image) ?? BootProblem(boot);
        if (problem is null && computers.Count == 0)
        {
            problem = leftAlone.Count == 0 ? "No computers were left to reimage." : $"{whyLeftAlone}.";
        }

        if (problem is not null)
        {
            step.Started = Utc;
            step.End(Failed, Utc, $"{problem} Nothing was changed.");
            StopAfterFailure(run);
            return true;
        }

        var by = Starter(run);
        var ticket = Installs.NewTicket();
        var tokens = computers.ToDictionary(client => client.Id, client => installs.Begin(new Install
        {
            Computer = client.Computer.Split('.')[0],
            Client = client.Id,
            Setup = setup!.Id,
            SetupName = setup.Name,
            Image = image!.Id,
            Run = run.Id,
            Ticket = ticket,
            By = by,
            Address = client.Address,
        }));

        var name = NameOf(run);
        var install = ReimageStep.Make(new ReimageOrder(setup!.Name, image!.Size, boot!.Servers, ticket, boot.WimHash, part.Set));
        var order = new NewDeviceJob(by, DeviceJobs.ByJob, name, [install], TimeToTake(run)) { Secrets = tokens };
        var sent = devices.Add(order, computers);

        step.State = Running;
        step.Device = sent.Id;
        step.Started = Utc;
        step.Parts = 1;
        step.Note = leftAlone.Count == 0 ? null : $"{whyLeftAlone}.";
        run.Problem ??= step.Note;
        run.Clients = [.. computers.Select(client => client.Id)];
        history.Save(run);

        var what = $"The job {name} is reimaging {Workflows.Computers(computers)} with {setup.Name}";
        log.Record(
            by,
            null,
            "clients",
            "imaging.reimage",
            what,
            "ok",
            $"Run {run.Id}, Devices job {sent.Id}, image {image.Name}",
            target: Workflows.Computers(computers));
        return false;
    }

    private (List<Client> Computers, List<(string Client, string Why)> LeftAlone) WhoToReimage(JobRun run)
    {
        List<Client> computers = [];
        List<(string Client, string Why)> leftAlone = [];
        var busy = installs.Busy();
        foreach (var client in ApprovedOf(run))
        {
            if (Installs.Never(client) is { } never)
            {
                leftAlone.Add((client.Id, never));
            }
            else if (busy.Contains(client.Id))
            {
                leftAlone.Add((client.Id, $"Windows is already being installed on {client.Computer}"));
            }
            else
            {
                computers.Add(client);
            }
        }

        return (computers, leftAlone);
    }

    private static string? ImageProblem(Setup? setup, WinImage? image)
    {
        if (setup is null)
        {
            return "The setup was deleted.";
        }

        if (image is null)
        {
            return $"The setup {setup.Name} has no image to install.";
        }

        return File.Exists(image.File) ? null : $"The image {image.Name} is not in {Path.GetDirectoryName(image.File)} any more.";
    }

    private static string? BootProblem(BootFile? boot) => boot is { WimHash.Length: > 0 }
        ? null
        : "The boot image has not been made for this version yet. Download it under Imaging, Boot media, then run the job again.";

    // false until every computer is done or given up on
    private bool HearFromReimage(JobRun run)
    {
        var step = run.Steps[run.At];
        var answers = AnswersFor(step.Device).ToDictionary(answer => answer.Client);
        foreach (var install in installs.Of(run.Id).Where(Installs.Going))
        {
            if (install.State == Installs.Waiting && answers.GetValueOrDefault(install.Client!) is { } answer)
            {
                HearFrom(install, answer, step.Device!);
            }
            else if (install.State == Installs.Restarting && clients.Find(install.Client!)?.LastSeen > install.Heard + CameBack)
            {
                installs.Fail(install.Id, "It started its old Windows again and not the imaging tool. Nothing was changed.");
            }
        }

        var all = installs.Of(run.Id);
        var note = ReimageNote(all);
        if (all.Any(Installs.Going))
        {
            if (step.Note != note)
            {
                step.Note = note;
                history.Save(run);
            }

            return false;
        }

        var done = all.Where(install => install.State == Installs.Done).ToList();
        var failed = all.Where(install => install.State == Installs.Failed).ToList();
        var skipped = all.Where(install => install.State == Installs.Skipped).ToList();
        run.Clients = [.. done.Select(install => install.Client!)];
        run.FailedOn = [.. run.FailedOn.Union(failed.Select(install => install.Client!))];
        run.OffOn = [.. run.OffOn.Union(skipped.Select(install => install.Client!))];
        if (failed.Count > 0)
        {
            run.Problem ??= $"{failed[0].Computer}: {failed[0].Problem}";
        }

        // no computers at all counts as skipped here, not as done
        step.End(all.Count == 0 ? Skipped : Outcome(failed.Count, done.Count, all.Count), Utc, note);
        run.At++;
        if (done.Count == 0)
        {
            StopAfterFailure(run);
            return true;
        }

        history.Save(run);
        return true;
    }

    // how the restart into the imaging tool went
    private void HearFrom(Install install, Answer answer, string device)
    {
        switch (answer.State)
        {
            case DeviceJobs.Done:
                installs.Restarted(install.Id);
                break;
            case DeviceJobs.Expired:
                installs.Leave(install.Id, "It was off.");
                break;
            case DeviceJobs.Cancelled:
                installs.Leave(install.Id, "It was cancelled.");
                break;
            case DeviceJobs.Failed when answer.Steps.FirstOrDefault()?.Exit == ReimageStep.WasSignedIn:
                installs.Leave(install.Id, LastLine(device, answer.Client) ?? "Someone is signed in.");
                break;
            case DeviceJobs.Failed or DeviceJobs.Refused or DeviceJobs.NoAnswer:
                var why = LastLine(device, answer.Client) ?? answer.Problem;
                installs.Fail(install.Id, why ?? "It could not start. Nothing was changed.");
                break;
        }
    }

    private static string ReimageNote(IReadOnlyList<Install> all)
    {
        List<string> said = [];
        var going = all.Where(Installs.Going).ToList();
        if (all.Count > 1 || going.Count == 0)
        {
            said.Add($"Windows was installed on {all.Count(install => install.State == Installs.Done)} of {all.Count}.");
        }

        var notDone = all.Where(install => install.State == Installs.Failed)
            .Concat(all.Where(install => install.State == Installs.Skipped))
            .ToList();
        said.AddRange(notDone.Take(3).Select(install => $"{install.Computer}: {install.Problem}"));
        if (notDone.Count > 3)
        {
            said.Add($"And {notDone.Count - 3} more.");
        }

        said.AddRange(going.Take(5).Select(install => $"{install.Computer} is {Installs.Doing(install)}."));
        return string.Join(" ", said);
    }

    // the last thing it wrote is why it stopped
    private string? LastLine(string device, string client)
    {
        var line = devices.Output(device, client)?.FirstOrDefault()?.Trim().Split('\n')[^1].Trim();
        return string.IsNullOrEmpty(line) ? null : line;
    }
}
