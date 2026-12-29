namespace RabbidLab.Server;

/// <summary>Installing Windows from an image: approving a new computer (Imaging, New computers), and what the imaging tool asks for and says while it works, with its token and no sign-in.
/// Approving takes Manage jobs, Approve computers, Confirm it's you and the right to do the setup's steps by hand.</summary>
public static class InstallsApi
{
    private const string TokenHeader = "X-Install";

    public static void MapInstallsApi(this WebApplication app)
    {
        // The new computers that wait, and the ones Windows was installed on in the last week.
        app.MapGet("/api/imaging/new", (HttpContext context, NewComputers waiting, Installs installs, Clients clients, JobHistory history) =>
        {
            if (!JobPermissions.CanSee(context))
            {
                return Access.NotAllowed();
            }
            var orders = installs.All().Where(i => i.New).ToList();
            var here = waiting.All().Where(c => orders.All(i => i.Id != c.Install || i.State == Installs.Failed)).ToList();
            return Results.Ok(new
            {
                canApprove = Access.Can(context, Permissions.JobsManage) && Access.Can(context, Permissions.SeatsApprove),
                waiting = here.Select(c => new
                {
                    id = c.Id, serial = c.Serial, maker = c.Maker, model = c.Model, mac = c.Mac, memory = c.Memory, via = c.Via, address = c.Address, started = c.Started, heard = c.Heard, here = waiting.Here(c),
                    disks = c.Disks, problem = c.Problem,
                }),
                // One that started from the boot media again has a line above.
                installs = orders.Where(i => !here.Any(c => c.Serial == i.Serial && c.Mac == i.Mac && waiting.Here(c))).Select(i => new
                {
                    id = i.Id, computer = i.Computer, serial = i.Serial, model = i.Model, mac = i.Mac, via = i.Via, address = i.Address, setup = i.Setup, setupName = i.SetupName, state = i.State, percent = i.Percent,
                    problem = i.Problem, by = i.By, started = i.Started, finished = i.Finished, client = clients.Find(i.Client ?? "") is { } c && DeviceGroups.Sees(context, c) ? c.Id : null, run = RunOf(history, i),
                }),
            });
        });

        app.MapPost("/api/imaging/new/{id}/approve", (string id, ApproveForm form, HttpContext context, NewComputers waiting, Installs installs, SetupStore setups, Images images, Clients clients,
            DeviceGroups groups, Inventories inventories, Confirmations confirm, ActivityLog log) =>
        {
            if ((Access.RefuseUnless(context, Permissions.JobsManage) ?? Access.RefuseUnless(context, Permissions.SeatsApprove)) is { } notAllowed)
            {
                return notAllowed;
            }
            if (waiting.Find(id) is not { } pc)
            {
                return Results.NotFound(new { error = "That computer is no longer in the list." });
            }
            if (setups.Find(form.Setup) is not { } setup)
            {
                return Results.BadRequest(new { error = "Select a setup." });
            }
            if (images.Find(setup.Image) is not { } image)
            {
                return Results.BadRequest(new { error = $"The setup {setup.Name} has no image to install. Select one on its page first." });
            }
            if (!File.Exists(image.File))
            {
                return Results.BadRequest(new { error = $"The image {image.Name} is not in {Path.GetDirectoryName(image.File)} any more." });
            }
            var name = form.Name?.Trim().ToUpperInvariant() ?? "";
            if (Installs.NameProblem(name) is { } bad)
            {
                return Results.BadRequest(new { error = bad });
            }
            if (WhyNot(waiting, installs, pc, form.Disk, image, out var disk) is { } why)
            {
                return Results.BadRequest(new { error = why });
            }
            // A name in Devices belongs to that computer. The same computer, by its serial number, comes back as itself.
            var known = clients.All().FirstOrDefault(c => string.Equals(c.Computer.Split('.')[0], name, StringComparison.OrdinalIgnoreCase));
            if (known is not null && (known.Approved is null || pc.Serial.Length == 0 || !string.Equals(inventories.Get(known.Id)?.Serial, pc.Serial, StringComparison.OrdinalIgnoreCase)))
            {
                return Results.BadRequest(new { error = $"{name} is another computer in Devices. Enter another name." });
            }
            if (known is not null && Installs.Never(known) is { } never)
            {
                return Results.BadRequest(new { error = $"{never}." });
            }
            // Its steps run on it in the group it gets by itself, so whoever approves it can do them there.
            var steps = setups.Steps(setup);
            if (ImagingApi.Refused(context, steps) is { } above)
            {
                return above;
            }
            if (!ImagingApi.Reaches(context, [.. JobPermissions.NeedsOf(context, steps), Permissions.SeatsApprove], known ?? new Client { Computer = name, Os = image.Os }))
            {
                return Results.Json(new { error = $"Your roles cannot run this setup's steps on computers in {groups.Find(groups.Of(known ?? new Client { Computer = name, Os = image.Os }))?.Name ?? "their group"}." },
                    statusCode: StatusCodes.Status403Forbidden);
            }
            if (confirm.Refuse(context) is { } refused)
            {
                return refused;
            }
            var order = new Install
            {
                New = true, Computer = name, Client = known?.Id, Setup = setup.Id, SetupName = setup.Name, Image = image.Id, Serial = pc.Serial, Model = pc.Kind.Length == 0 ? null : pc.Kind, Mac = pc.Mac, Via = pc.Via,
                Address = pc.Address, Disk = disk!.Number, DiskSize = disk.Size, By = ActivityLog.Who(context),
            };
            installs.Begin(order); // the computer gets a token of its own when it next asks
            (pc.Install, pc.Problem) = (order.Id, null);
            log.Record(context, "clients", "imaging.approve", $"Approved {BootApi.Words(pc)} to be set up as {name} with {setup.Name}", "ok", $"Image {image.Name}. Erases disk {disk.Number}, {disk.Name ?? "unnamed"}.");
            return Results.Ok(new { id = order.Id });
        });

        // A finished one leaves the list. The computer stays in Devices.
        app.MapPost("/api/imaging/installs/{id}/remove", (string id, HttpContext context, Installs installs, ActivityLog log) =>
        {
            if (Access.RefuseUnless(context, Permissions.JobsManage) is { } refused)
            {
                return refused;
            }
            if (installs.Find(id) is not { New: true } i)
            {
                return Results.NotFound(new { error = "That computer is no longer in the list." });
            }
            if (Installs.Going(i))
            {
                return Results.BadRequest(new { error = $"Windows is being installed on {i.Computer}. Wait for it to finish." });
            }
            installs.Remove(id);
            log.Record(context, "clients", "boot.remove", $"Removed the new computer {i.Computer} from the list");
            return Results.Ok();
        });

        // The imaging tool: what to install, how it goes, the image, and why it stopped.
        app.MapPost($"{BootApi.Start}/install/begin", (InstallSay form, Installs installs, Images images, ActivityLog log, JobRunner runner) =>
        {
            if (installs.ByToken(form.Token) is not { } i)
            {
                return Results.NotFound();
            }
            if (images.Find(i.Image) is not { } image || !File.Exists(image.File))
            {
                Failed(installs, log, runner, i, "The image is not on the server any more.");
                return Results.NotFound();
            }
            return Results.Ok(new { computer = i.Computer, setup = i.SetupName, image = image.Name, size = image.Size, hash = image.Hash, room = Installs.Room(image.Size), disk = i.Disk, diskSize = i.DiskSize, again = !i.New });
        });
        app.MapPost($"{BootApi.Start}/install/say", (InstallSay form, Installs installs, JobRunner runner) =>
        {
            if (installs.ByToken(form.Token) is not { } i)
            {
                return Results.NotFound();
            }
            installs.Say(i.Id, form.State, form.Percent ?? 0);
            Tell(runner, i);
            return Results.Ok();
        });
        app.MapGet($"{BootApi.Start}/install/image", (HttpContext context, Installs installs, Images images) =>
            installs.ByToken(context.Request.Headers[TokenHeader]) is { } i && images.Find(i.Image) is { } image && File.Exists(image.File)
                ? Results.File(image.File, "application/octet-stream", enableRangeProcessing: true) : Results.NotFound());
        app.MapPost($"{BootApi.Start}/install/failed", (InstallSay form, Installs installs, ActivityLog log, JobRunner runner) =>
        {
            if (installs.ByToken(form.Token) is not { } i)
            {
                return Results.NotFound();
            }
            Failed(installs, log, runner, i, string.IsNullOrWhiteSpace(form.Why) ? "The imaging tool stopped." : new string([.. form.Why.Where(x => !char.IsControl(x))]).Trim());
            return Results.Ok();
        });
    }

    /// <summary>The new Windows' client joined with its install's token: the computer is itself in Devices, approved by whoever approved the install. A new computer gets the setup's steps now; one that a job reimages gets them from the job.</summary>
    public static (Client Client, string Secret)? Joined(HttpContext context, Install order, JoinForm form)
    {
        var services = context.RequestServices;
        var (installs, runner, log) = (services.GetRequiredService<Installs>(), services.GetRequiredService<JobRunner>(), services.GetRequiredService<ActivityLog>());
        var from = ActivityLog.Address(context);
        if (services.GetRequiredService<Clients>().JoinInstalled(order.Client, new JoiningComputer(order.Computer, form.Os, form.Version, from), order.By) is not var (client, secret))
        {
            return null;
        }
        if (installs.Joined(order.Id, client.Id) is null)
        {
            return (client, secret); // its first join got through, and the answer did not
        }
        log.Record($"The client on {client.Computer}", from, "clients", "imaging.installed", $"Windows was installed on {client.Computer} with {order.SetupName}", "ok");
        services.GetRequiredService<DeviceActivity>().Note(client.Id, DeviceActivity.Link, "Windows installed", $"From the setup {order.SetupName}. Everything that was on the disk was erased.", order.By);
        if (!order.New)
        {
            runner.Poke();
            return (client, secret);
        }
        var setups = services.GetRequiredService<SetupStore>();
        if (setups.Find(order.Setup) is { } setup && setups.Steps(setup) is { Count: > 0 } steps)
        {
            var wanted = new StepsToRun(Imaging.RunPrefix + setup.Id, $"Set up {client.Computer} with {setup.Name}", steps);
            installs.SetRun(order.Id, runner.RunSteps(wanted, [client.Id], order.By).Id);
        }
        // A workflow that reimages computers when they are approved would start this one over.
        var workflows = services.GetRequiredService<Workflows>();
        workflows.Happened(Workflows.Approved, client, w => !workflows.Reimages(w.Steps));
        return (client, secret);
    }

    // Why Windows can't go on this computer, or null with the disk it goes on.
    private static string? WhyNot(NewComputers waiting, Installs installs, NewComputer pc, int? number, WinImage image, out HelloDisk? disk)
    {
        disk = null;
        if (!waiting.Here(pc))
        {
            return "That computer stopped responding. Start it from the boot media again.";
        }
        if (installs.Find(pc.Install) is { } order && Installs.Going(order))
        {
            return "That computer is already approved.";
        }
        if (pc.Disks is not { } disks)
        {
            return "That computer started from boot media made by an older version. Download it again under Boot media, and start the computer from the new one.";
        }
        var fits = disks.Where(d => d.Size >= Installs.Room(image.Size)).ToList();
        if (fits.Count == 0)
        {
            return $"The image needs a disk of {Installs.Room(image.Size) >> 30} GB. {(disks.Count == 0 ? "Windows PE found no disk in that computer. It may need a storage driver." : "That computer has none.")}";
        }
        disk = number is null && fits.Count == 1 ? fits[0] : fits.FirstOrDefault(d => d.Number == number);
        return disk is null ? "Select the disk to erase." : null;
    }

    private static void Failed(Installs installs, ActivityLog log, JobRunner runner, Install i, string why)
    {
        installs.Fail(i.Id, why);
        if (i.New)
        {
            log.Record(i.By, null, "clients", "imaging.install", $"Could not install Windows on {i.Computer}", "failed", why);
        }
        Tell(runner, i);
    }

    // A job that reimages waits for this.
    private static void Tell(JobRunner runner, Install i)
    {
        if (!i.New)
        {
            runner.Poke();
        }
    }

    // How the setup's steps went on a new computer, once Windows is on it.
    private static object? RunOf(JobHistory history, Install i) => i.Run is not { } id || history.Find(id) is not { } run ? null
        : new { id = run.Id, state = run.State, step = run.At < run.Steps.Count ? run.Steps[run.At].Title : null, at = run.At, steps = run.Steps.Count, problem = run.Problem };
}

/// <summary>Which setup a new computer gets, its name, and the disk to erase when it has more than one.</summary>
public sealed record ApproveForm(string? Setup, string? Name, int? Disk = null);

/// <summary>What the imaging tool says about an install, always with its token.</summary>
public sealed record InstallSay(string? Token, string? State = null, int? Percent = null, string? Why = null);
