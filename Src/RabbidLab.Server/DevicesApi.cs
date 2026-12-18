using RabbidLab.Shared;

namespace RabbidLab.Server;

/// <summary>Devices actions: scripts, jobs and workflows. Anything that runs code on a computer needs its own permission plus Confirm it's you (Confirm.cs), and is logged with the SHA-256 of what ran. WMI queries are reads.</summary>
public static class DevicesApi
{
    /// <summary>More computers than this in one run and the page has to send how many, typed by the person.</summary>
    public const int Brake = 10;

    /// <summary>How long a computer that's offline has to take a job someone ran by hand.</summary>
    public static readonly TimeSpan Life = TimeSpan.FromHours(24);

    /// <summary>How long it has to take a lock, sign-out, shut down or message: those are for now, not tomorrow.</summary>
    public static readonly TimeSpan Soon = TimeSpan.FromMinutes(15);

    /// <summary>The first client that answers WMI queries.</summary>
    public static readonly Version WmiFrom = new(1, 1, 173);

    /// <summary>At most this many computers in one WMI query.</summary>
    public const int WmiMost = 50;

    private static readonly string[] Doing = [Permissions.SeatsActions, Permissions.SeatsInstalls, Permissions.ScriptsRun, Permissions.ScriptsEdit, Permissions.Workflows];

    public static void MapDevicesApi(this WebApplication app)
    {
        MapWmi(app);

        // Whether this session confirmed who it is lately, and what it's asked for when it hasn't.
        app.MapGet("/api/confirm", (HttpContext context, Confirmations confirm) =>
            Results.Ok(new { until = confirm.Until(context), method = confirm.Method(context.User) }));

        app.MapPost("/api/confirm", async (ConfirmForm form, HttpContext context, Confirmations confirm, ActivityLog log) =>
        {
            if (Access.Refuse(context) is { } refused)
            {
                return refused;
            }
            if (await confirm.Confirm(context, form.Code, form.Password, context.RequestAborted) is { } problem)
            {
                log.Record(context, "access", "confirm.failed", "Identity confirmation failed", "failed", problem);
                return Results.BadRequest(new { error = problem });
            }
            return Results.Ok(new { until = confirm.Until(context) });
        });

        // The script library, for whoever may run or write scripts, or put them in workflows.
        app.MapGet("/api/devices/scripts", (HttpContext context, DeviceScripts scripts, Workflows workflows) =>
            !Seeing(context, Permissions.ScriptsRun, Permissions.ScriptsEdit, Permissions.Workflows) ? Access.NotAllowed()
            : Results.Ok(scripts.All().Select(s => new
            {
                id = s.Id, name = s.Name, about = s.About, language = s.Language, text = s.Text, minutes = s.Minutes, by = s.By, changed = s.Changed, builtIn = s.BuiltIn,
                workflows = workflows.Using(s.Id).Select(w => w.Name),
            })));

        app.MapPost("/api/devices/scripts", (ScriptForm form, HttpContext context, DeviceScripts scripts, Confirmations confirm, ActivityLog log) =>
        {
            if ((Access.RefuseUnless(context, Permissions.ScriptsEdit) ?? confirm.Refuse(context)) is { } refused)
            {
                return refused;
            }
            var (script, problem) = scripts.Save(form.Id, form.Name, form.About, form.Language, form.Text, form.Minutes, ActivityLog.Who(context));
            if (script is null)
            {
                return Results.BadRequest(new { error = problem });
            }
            log.Record(context, "clients", "script.save", $"{(string.IsNullOrEmpty(form.Id) ? "Added" : "Changed")} the script {script.Name}", "ok", $"SHA-256 {DeviceActions.Fingerprint([Workflows.Step(script)])}");
            return Results.Ok(new { id = script.Id });
        });

        app.MapPost("/api/devices/scripts/{id}/delete", (string id, HttpContext context, DeviceScripts scripts, Workflows workflows, Confirmations confirm, ActivityLog log) =>
        {
            if ((Access.RefuseUnless(context, Permissions.ScriptsEdit) ?? confirm.Refuse(context)) is { } refused)
            {
                return refused;
            }
            if (BuiltInScripts.Is(id))
            {
                return Results.BadRequest(new { error = "Built-in scripts cannot be deleted." });
            }
            if (workflows.Using(id) is { Count: > 0 } used)
            {
                return Results.BadRequest(new { error = $"The workflow {used[0].Name} uses this script. Remove the script from the workflow first." });
            }
            if (scripts.Delete(id) is not { } gone)
            {
                return Results.NotFound(new { error = "That script no longer exists." });
            }
            log.Record(context, "clients", "script.delete", $"Deleted the script {gone.Name}");
            return Results.Ok();
        });

        // Apps on the Installs page with the computers that have each (from Installed apps). People who can edit workflows see them too, to pick an install step.
        app.MapGet("/api/devices/apps", (HttpContext context, DeviceApps apps, Clients clients, Inventories inventories, Workflows workflows) =>
        {
            if (!Seeing(context, Permissions.SeatsInstalls, Permissions.Workflows))
            {
                return Access.NotAllowed();
            }
            List<(Client Client, IReadOnlyDictionary<string, DeviceProgram> Has)> on = !Access.Can(context, Permissions.SeatsView) ? []
                : [.. clients.All().Where(c => c.Approved is not null && DeviceGroups.Can(context, Permissions.SeatsView, c)).Select(c => (c, apps.On(inventories.Get(c.Id))))];
            var flows = workflows.All();
            return Results.Ok(apps.All().Select(a => new
            {
                id = a.Id, name = a.Name, publisher = a.Publisher, about = a.About, category = a.Category, winget = a.Winget, shows = a.Shows, builtIn = a.BuiltIn, by = a.By, changed = a.Changed,
                extensions = a.Extensions.Select(e => new { id = e.Id, name = e.Name }),
                on = on.Where(x => x.Has.ContainsKey(a.Id)).Select(x => new { id = x.Client.Id, computer = x.Client.Computer, version = x.Has[a.Id].Version })
                    .OrderBy(x => x.computer, StringComparer.OrdinalIgnoreCase),
                workflows = flows.Where(w => w.Steps.Any(s => s.Kind == Workflows.InstallApp && s.App == a.Id)).Select(w => w.Name),
            }));
        });

        // What installing one runs, to the letter. Asked for when its panel opens, not with the list.
        app.MapGet("/api/devices/apps/{id}/script", (string id, HttpContext context, DeviceApps apps) =>
            !Seeing(context, Permissions.SeatsInstalls, Permissions.Workflows) ? Access.NotAllowed()
            : apps.Find(id) is not { } a ? Results.NotFound(new { error = "That app no longer exists." })
            : Results.Ok(new { text = DeviceApps.Step(a).Text, minutes = DeviceApps.Minutes }));

        app.MapPost("/api/devices/apps", (AppForm form, HttpContext context, DeviceApps apps, Confirmations confirm, ActivityLog log) =>
        {
            if ((Access.RefuseUnless(context, Permissions.SeatsInstalls) ?? confirm.Refuse(context)) is { } refused)
            {
                return refused;
            }
            var (made, problem) = apps.Save(form, ActivityLog.Who(context));
            if (made is null)
            {
                return Results.BadRequest(new { error = problem });
            }
            log.Record(context, "clients", "app.save", $"{(string.IsNullOrEmpty(form.Id) ? "Added" : "Changed")} the app {made.Name} on Installs", "ok", $"winget {made.Winget}");
            return Results.Ok(new { id = made.Id });
        });

        app.MapPost("/api/devices/apps/{id}/delete", (string id, HttpContext context, DeviceApps apps, Workflows workflows, Confirmations confirm, ActivityLog log) =>
        {
            if ((Access.RefuseUnless(context, Permissions.SeatsInstalls) ?? confirm.Refuse(context)) is { } refused)
            {
                return refused;
            }
            if (BuiltInApps.Is(id))
            {
                return Results.BadRequest(new { error = "Built-in apps cannot be deleted." });
            }
            if (workflows.Installing(id) is { Count: > 0 } used)
            {
                return Results.BadRequest(new { error = $"The workflow {used[0].Name} installs this app. Remove the app from the workflow first." });
            }
            if (apps.Delete(id) is not { } gone)
            {
                return Results.NotFound(new { error = "That app no longer exists." });
            }
            log.Record(context, "clients", "app.delete", $"Deleted the app {gone.Name} from Installs");
            return Results.Ok();
        });

        // Runs a library script, a script typed in, a restart, Windows updates or app installs on the computers picked.
        app.MapPost("/api/devices/run", (RunForm form, HttpContext context, Clients clients, DeviceScripts scripts, DeviceApps apps, DeviceJobs jobs, Confirmations confirm, ActivityLog log) =>
        {
            var typed = form.Kind == DeviceJobs.Script && string.IsNullOrEmpty(form.Script);
            var needs = form.Kind switch
            {
                DeviceJobs.Script => typed ? Permissions.ScriptsEdit : Permissions.ScriptsRun,
                DeviceJobs.Install => Permissions.SeatsInstalls,
                DeviceJobs.Restart or DeviceJobs.Updates or DeviceJobs.Printer or DeviceJobs.Check
                    or DeviceJobs.Lock or DeviceJobs.SignOut or DeviceJobs.Shutdown or DeviceJobs.Message or DeviceJobs.Client or DeviceJobs.GpUpdate => Permissions.SeatsActions,
                _ => null,
            };
            if (needs is null)
            {
                return Results.BadRequest(new { error = "Select a script or action to run." });
            }
            if ((Access.RefuseUnless(context, needs) ?? confirm.Refuse(context)) is { } refused)
            {
                return refused;
            }
            List<Client> on = [.. (form.Clients ?? []).Distinct().Select(clients.Find).OfType<Client>().Where(c => c.Approved is not null)];
            if (on.Count == 0)
            {
                return Results.BadRequest(new { error = "Select at least one approved computer." });
            }
            if (DeviceGroups.Refuse(context, needs, on) is { } above)
            {
                return above;
            }
            if (on.Count > Brake && form.Count != on.Count)
            {
                return Results.BadRequest(new { error = $"This affects {on.Count} computers. Type {on.Count} to confirm.", count = on.Count });
            }
            JobStep step;
            string title;
            List<JobStep> steps = []; // more than one only for installs: a step for each app
            string? installed = null;
            if (form.Kind == DeviceJobs.Install)
            {
                var ids = (form.Apps ?? []).Distinct().ToList();
                List<DeviceApp> picked = [.. ids.Select(apps.Find).OfType<DeviceApp>()];
                if (picked.Count == 0 || picked.Count != ids.Count)
                {
                    return Results.BadRequest(new { error = picked.Count == 0 ? "Select an app to install." : "One of the selected apps no longer exists." });
                }
                if (picked.Count > DeviceApps.MostAtOnce)
                {
                    return Results.BadRequest(new { error = $"You can install up to {DeviceApps.MostAtOnce} apps at a time." });
                }
                steps = [.. picked.Select(DeviceApps.Step)];
                installed = DeviceApps.Names(picked);
                (step, title) = (steps[0], $"Install {installed}");
            }
            else if (form.Kind == DeviceJobs.Printer)
            {
                var (made, named, problem) = PrinterActions.Make(form.Printer);
                if (made is null)
                {
                    return Results.BadRequest(new { error = problem });
                }
                (step, title) = (made, named);
            }
            else if (form.Kind == DeviceJobs.Restart)
            {
                (step, title) = (DeviceActions.Restart(), "Restart");
            }
            else if (form.Kind == DeviceJobs.Client)
            {
                (step, title) = (DeviceActions.UpdateClient(), "Update the client");
            }
            else if (form.Kind == DeviceJobs.GpUpdate)
            {
                (step, title) = (DeviceActions.GpUpdate(), "Run gpupdate");
            }
            else if (form.Kind == DeviceJobs.Lock)
            {
                (step, title) = (DeviceActions.Lock(), "Lock");
            }
            else if (form.Kind == DeviceJobs.SignOut)
            {
                (step, title) = (DeviceActions.SignOut(), "Sign everyone out");
            }
            else if (form.Kind == DeviceJobs.Shutdown)
            {
                (step, title) = (DeviceActions.Shutdown(), "Shut down");
            }
            else if (form.Kind == DeviceJobs.Message)
            {
                if (DeviceActions.MessageProblem(form.Text) is { } problem)
                {
                    return Results.BadRequest(new { error = problem });
                }
                (step, title) = (DeviceActions.Message(form.Text!), "Send a message");
            }
            else if (form.Kind == DeviceJobs.Check)
            {
                (step, title) = (DeviceActions.CheckUpdates(), "Check for updates");
            }
            else if (form.Kind == DeviceJobs.Updates)
            {
                (step, title) = (DeviceActions.InstallUpdates(), "Install Windows updates");
            }
            else if (typed)
            {
                if (DeviceScripts.Problem(form.Language, form.Text) is { } problem)
                {
                    return Results.BadRequest(new { error = problem });
                }
                title = "A script typed in";
                step = new JobStep { Title = title, Language = form.Language!, Text = DeviceScripts.Clean(form.Text!), Minutes = DeviceScripts.Minutes(form.Minutes) };
            }
            else if (scripts.Find(form.Script) is { } script)
            {
                (step, title) = (Workflows.Step(script), script.Name);
            }
            else
            {
                return Results.NotFound(new { error = "That script no longer exists." });
            }
            // Lock, sign out, shut down and message are for right now: an offline computer doesn't get them later.
            var now = form.Kind is DeviceJobs.Lock or DeviceJobs.SignOut or DeviceJobs.Shutdown or DeviceJobs.Message or DeviceJobs.Client or DeviceJobs.GpUpdate;
            if (steps.Count == 0)
            {
                steps.Add(step);
            }
            var job = jobs.Add(ActivityLog.Who(context), form.Kind!, title, steps, on, now ? Soon : Life, typed ? null : form.Script);
            var computers = Workflows.Computers(on);
            log.Record(context, "clients", "job.run", form.Kind switch
            {
                DeviceJobs.Printer or DeviceJobs.Check => $"{title} on {computers}",
                DeviceJobs.Install => $"Installed {installed} on {computers}",
                DeviceJobs.Script => $"Ran {(typed ? "an ad hoc script" : $"the script {title}")} on {computers}",
                DeviceJobs.Restart => $"Restarted {computers}",
                DeviceJobs.Lock => $"Locked {computers}",
                DeviceJobs.SignOut => $"Signed everyone out of {computers}",
                DeviceJobs.Shutdown => $"Shut down {computers}",
                DeviceJobs.Message => $"Sent a message to {computers}",
                DeviceJobs.Client => $"Updated the client on {computers}",
                DeviceJobs.GpUpdate => $"Ran gpupdate on {computers}",
                _ => $"Installed Windows updates on {computers}",
            }, "ok", $"Job {job.Id}, SHA-256 {DeviceActions.Fingerprint(steps)}{(form.Kind == DeviceJobs.Message ? $", message: {form.Text!.Trim()}" : "")}");
            return Results.Ok(new { id = job.Id });
        });

        // Wake-on-LAN for the selected computers: a broadcast, no code on any computer, so just the permission and a log line.
        app.MapPost("/api/devices/wake", async (WakeForm form, HttpContext context, Clients clients, Waker waker, ActivityLog log) =>
        {
            if (Access.RefuseUnless(context, Permissions.SeatsActions) is { } refused)
            {
                return refused;
            }
            List<Client> on = [.. (form.Clients ?? []).Distinct().Select(clients.Find).OfType<Client>().Where(c => c.Approved is not null)];
            if (on.Count == 0)
            {
                return Results.BadRequest(new { error = "Select at least one approved computer." });
            }
            if (DeviceGroups.Refuse(context, Permissions.SeatsActions, on) is { } above)
            {
                return above;
            }
            if (on.Count > Waker.Most)
            {
                return Results.BadRequest(new { error = $"You can wake up to {Waker.Most} computers at a time." });
            }
            var results = await waker.Wake(on, context.RequestAborted);
            log.Record(context, "clients", "devices.wake", $"Sent a wake-up to {Workflows.Computers(on)}", results.Any(r => r.Problem is null) ? "ok" : "failed",
                string.Join("; ", results.Select(r => r.Problem is null ? $"{r.Computer} from {string.Join(" and ", r.Via)}" : $"{r.Computer}: {r.Problem}")));
            return Results.Ok(new { results = results.Select(r => new { client = r.Client, computer = r.Computer, sent = r.Problem is null, via = r.Via, problem = r.Problem }) });
        });

        // The jobs, newest first: one line each, or with ?client= the ones for one computer.
        // A computer in a group where their roles have no level is left out of every job, and a job that ran only on such computers is not listed.
        app.MapGet("/api/devices/jobs", (string? client, HttpContext context, DeviceJobs jobs) =>
        {
            if (!Seeing(context, Doing))
            {
                return Access.NotAllowed();
            }
            var hidden = DeviceGroups.HiddenIds(context);
            return Results.Ok(jobs.Read(all => all.Select(j => (Job: j, On: j.Targets.Where(t => !hidden.Contains(t.Client)).ToList()))
                .Where(x => x.On.Count > 0 && (client is null || x.On.Any(t => t.Client == client))).Select(x => new
                {
                    id = x.Job.Id, at = x.Job.At, by = x.Job.By, kind = x.Job.Kind, title = x.Job.Title, workflow = x.Job.Workflow, expires = x.Job.Expires,
                    computers = x.On.Count,
                    names = x.On.Take(3).Select(t => t.Computer).ToList(),
                    states = x.On.GroupBy(t => t.State).ToDictionary(g => g.Key, g => g.Count()),
                    state = client is null ? null : x.On.First(t => t.Client == client).State,
                }).ToList()));
        });

        // One job: exactly what ran, and how it went on each computer. A computer's output is asked for by itself.
        app.MapGet("/api/devices/jobs/{id}", (string id, HttpContext context, DeviceJobs jobs) =>
        {
            if (!Seeing(context, Doing))
            {
                return Access.NotAllowed();
            }
            var hidden = DeviceGroups.HiddenIds(context);
            return jobs.Read(all => all.FirstOrDefault(j => j.Id == id && j.Targets.Any(t => !hidden.Contains(t.Client))) is not { } j ? null : new
            {
                id = j.Id, at = j.At, by = j.By, kind = j.Kind, title = j.Title, workflow = j.Workflow, expires = j.Expires,
                steps = j.Steps.Select(s => new { title = s.Title, language = s.Language, text = s.Text, minutes = s.Minutes }).ToList(),
                targets = j.Targets.Where(t => !hidden.Contains(t.Client)).Select(t => new
                {
                    client = t.Client, computer = t.Computer, state = t.State, sent = t.Sent, finished = t.Finished, problem = t.Problem,
                    steps = t.Steps.Select(s => new { exit = s.Exit, seconds = s.Seconds, timedOut = s.TimedOut }).ToList(),
                }).ToList(),
            }) is { } job ? Results.Ok(job) : Results.NotFound(new { error = "That job is no longer in the job history." });
        });

        app.MapGet("/api/devices/jobs/{id}/output/{client}", (string id, string client, HttpContext context, DeviceJobs jobs) =>
            !Seeing(context, Doing) ? Access.NotAllowed() : Results.Ok(new { output = DeviceGroups.HiddenIds(context).Contains(client) ? [] : jobs.Output(id, client) ?? [] }));

        // Takes a job back from the computers that haven't taken it yet.
        app.MapPost("/api/devices/jobs/{id}/cancel", (string id, HttpContext context, DeviceJobs jobs, ActivityLog log) =>
        {
            if (Access.Refuse(context) is { } refused)
            {
                return refused;
            }
            if (!Seeing(context, Doing))
            {
                return Access.NotAllowed();
            }
            var cancelled = jobs.Cancel(id);
            if (cancelled > 0)
            {
                log.Record(context, "clients", "job.cancel", $"Cancelled a job for {cancelled} computer{(cancelled == 1 ? "" : "s")} that had not started it", "ok", $"Job {id}");
            }
            return Results.Ok(new { cancelled });
        });

        app.MapGet("/api/devices/workflows", (HttpContext context, Workflows workflows) =>
            !Seeing(context, Permissions.Workflows) ? Access.NotAllowed() : Results.Ok(workflows.All().Select(w => new
            {
                id = w.Id, name = w.Name, on = w.On, when = w.When, days = w.Days, time = w.Time, below = w.Below, @if = w.If, ifText = w.IfText,
                steps = w.Steps.Select(s => new { kind = s.Kind, script = s.Script, app = s.App }), by = w.By, changed = w.Changed, lastRun = w.LastRun, lastJob = w.LastJob,
                groups = w.Groups, // the groups it runs on; none of it means every group
                unpublished = w.Unpublished,
                // The changes saved but not published, as the same fields, and how many things they change.
                draft = w.Draft is not { } d ? null : new
                {
                    name = d.Name, when = d.When, days = d.Days, time = d.Time, below = d.Below, @if = d.If, ifText = d.IfText, groups = d.Groups,
                    steps = d.Steps.Select(s => new { kind = s.Kind, script = s.Script, app = s.App }), by = d.By, changed = d.Changed, changes = Workflows.Changes(w),
                },
            })));

        // A workflow can only do what the person saving it may do by hand.
        app.MapPost("/api/devices/workflows", (WorkflowForm form, HttpContext context, Workflows workflows, Confirmations confirm, ActivityLog log) =>
        {
            if ((Access.RefuseUnless(context, Permissions.Workflows) ?? confirm.Refuse(context)) is { } refused)
            {
                return refused;
            }
            var needs = Needs(form.Steps ?? []);
            if (needs.Any(p => !Access.Can(context, p)))
            {
                return Results.Json(new { error = "You do not have permission to run one of these steps, so you cannot add it to a workflow." }, statusCode: StatusCodes.Status403Forbidden);
            }
            // It runs in the groups where every one of its steps works for whoever saves it, and nowhere else. One that runs anywhere they can't is not theirs to change.
            var (on, everywhere) = Reach(context, needs);
            if (!string.IsNullOrEmpty(form.Id) && workflows.Find(form.Id) is { } old && !Covers(context, old, on, everywhere))
            {
                return Results.Json(new { error = AboveWorkflow(old) }, statusCode: StatusCodes.Status403Forbidden);
            }
            var (w, problem) = workflows.Save(form, ActivityLog.Who(context), everywhere ? null : on);
            if (w is null)
            {
                return Results.BadRequest(new { error = problem });
            }
            var drafted = w.Draft is not null || w.Unpublished;
            var what = drafted ? $"Saved a draft of the workflow {w.Draft?.Name ?? w.Name}" : form.Publish == true ? $"Published the workflow {w.Name}" : $"{(string.IsNullOrEmpty(form.Id) ? "Added" : "Changed")} the workflow {w.Name}";
            log.Record(context, "clients", drafted ? "workflow.draft" : "workflow.save", what, "ok", w.On ? "Enabled" : "Disabled");
            return Results.Ok(new { id = w.Id, published = !drafted });
        });

        app.MapPost("/api/devices/workflows/{id}/on", (string id, WorkflowOnForm form, HttpContext context, Workflows workflows, Confirmations confirm, ActivityLog log) =>
        {
            // Turning one off is never held up.
            if ((Access.RefuseUnless(context, Permissions.Workflows) ?? (form.On ? confirm.Refuse(context) : null)) is { } refused)
            {
                return refused;
            }
            if (form.On && workflows.Find(id) is { } off && Reach(context, Needs(off.Steps)) is var (mine, all) && !Covers(context, off, mine, all))
            {
                return Results.Json(new { error = AboveWorkflow(off) }, statusCode: StatusCodes.Status403Forbidden);
            }
            if (workflows.Enable(id, form.On) is not { } w)
            {
                return Results.NotFound(new { error = "That workflow no longer exists." });
            }
            log.Record(context, "clients", "workflow.on", $"{(form.On ? "Enabled" : "Disabled")} the workflow {w.Name}");
            return Results.Ok();
        });

        app.MapPost("/api/devices/workflows/{id}/run", (string id, HttpContext context, Workflows workflows, Confirmations confirm) =>
        {
            if ((Access.RefuseUnless(context, Permissions.Workflows) ?? confirm.Refuse(context)) is { } refused)
            {
                return refused;
            }
            if (workflows.Find(id) is not { } w)
            {
                return Results.NotFound(new { error = "That workflow no longer exists." });
            }
            if (w.Unpublished)
            {
                return Results.BadRequest(new { error = "Publish the workflow before running it." });
            }
            // Run by hand, it also stays on the computers this person's roles reach.
            return workflows.RunNow(w, ActivityLog.Who(context), c => DeviceGroups.Can(context, Permissions.Workflows, c)) is { } job ? Results.Ok(new { id = job.Id, computers = job.Targets.Count })
                : Results.BadRequest(new { error = "The workflow did not run. No approved computers that your roles work on match it, or one of its scripts was deleted." });
        });

        // Throwing a draft away changes nothing computers run.
        app.MapPost("/api/devices/workflows/{id}/discard", (string id, HttpContext context, Workflows workflows, ActivityLog log) =>
        {
            if (Access.RefuseUnless(context, Permissions.Workflows) is { } refused)
            {
                return refused;
            }
            if (workflows.Discard(id) is not { } w)
            {
                return Results.NotFound(new { error = "That workflow no longer exists." });
            }
            log.Record(context, "clients", "workflow.discard", $"Discarded the draft of the workflow {w.Name}");
            return Results.Ok();
        });

        app.MapPost("/api/devices/workflows/{id}/delete", (string id, HttpContext context, Workflows workflows, DevicePolicies policies, ActivityLog log) =>
        {
            if (Access.RefuseUnless(context, Permissions.Workflows) is { } refused)
            {
                return refused;
            }
            if (workflows.Delete(id) is not { } gone)
            {
                return Results.NotFound(new { error = "That workflow no longer exists." });
            }
            policies.ForgetWorkflow(id);
            log.Record(context, "clients", "workflow.delete", $"Deleted the workflow {gone.Name}");
            return Results.Ok();
        });

        // Client side: a client told jobs are waiting (ClientCommands) takes them here, each once, and reports below.
        app.MapPost("/api/clients/jobs/take", (HttpContext context, Clients clients, DeviceJobs jobs) =>
            ClientsApi.Caller(context, clients) is not { Approved: not null } c ? ClientsApi.Unknown()
            : Results.Ok(new { jobs = jobs.Take(c.Id).Select(j => new { id = j.Id, steps = j.Steps.Select(s => new { language = s.Language, text = s.Text, minutes = s.Minutes }) }) }));

        app.MapPost("/api/clients/jobs/done", (JobReport report, HttpContext context, Clients clients, DeviceJobs jobs) =>
            ClientsApi.Caller(context, clients) is not { } c ? ClientsApi.Unknown() : jobs.Finish(c.Id, report) ? Results.Ok() : Results.NotFound());
    }

    private static bool Seeing(HttpContext context, params string[] any) => any.Any(p => Access.Can(context, p));

    private static string AboveWorkflow(Workflow w) =>
        $"The workflow {w.Name} runs on computers in groups where your roles cannot run its steps. Someone whose roles can may change it or turn it on.";

    /// <summary>The permission each step of a workflow takes when it is done by hand.</summary>
    public static List<string> Needs(IEnumerable<WorkflowStep> steps) =>
        [.. steps.Select(s => s.Kind == Workflows.RunScript ? Permissions.ScriptsRun : s.Kind == Workflows.InstallApp ? Permissions.SeatsInstalls : Permissions.SeatsActions)];

    /// <summary>The groups where someone's roles let them manage workflows and do every one of these steps by hand, and whether that is everywhere, as it is for an administrator.</summary>
    private static (List<string> On, bool Everywhere) Reach(HttpContext context, IEnumerable<string> needs) => Works(context, needs.Append(Permissions.Workflows));

    /// <summary>The groups where one of someone's roles allows each of these permissions at the level it needs, and whether that is everywhere, as it is for an administrator.</summary>
    public static (List<string> On, bool Everywhere) Works(HttpContext context, IEnumerable<string> needs)
    {
        var (groups, roles, who) = (context.RequestServices.GetRequiredService<DeviceGroups>(), context.RequestServices.GetRequiredService<Roles>(), Who.Of(context.User));
        List<string> all = [.. needs.Distinct()];
        return ([.. groups.All().Where(g => all.All(p => roles.Works(who, p, groups.Chain(g.Id), DeviceGroups.Needs(p)))).Select(g => g.Id)], roles.IsAdmin(who));
    }

    /// <summary>Whether someone's roles let them manage workflows and do every step of this one by hand in each of these groups: what it takes to make it run there (DevicePolicies.cs).</summary>
    public static bool Reaches(HttpContext context, Workflow w, IEnumerable<string> groups) => Reach(context, Needs(w.Steps)) is var (on, everywhere) && (everywhere || groups.All(on.Contains));

    /// <summary>Whether someone's reach takes in every group a workflow runs on.</summary>
    private static bool Covers(HttpContext context, Workflow w, List<string> on, bool everywhere)
    {
        var all = context.RequestServices.GetRequiredService<DeviceGroups>().All().Select(g => g.Id).ToList();
        return everywhere || (w.Groups ?? all).Where(all.Contains).All(on.Contains);
    }

    /// <summary>Whether the caller may see what was run on computers: the jobs, and the tasks in a computer's activity.</summary>
    public static bool SeesJobs(HttpContext context) => Seeing(context, Doing);

    // WMI queries: a read on each selected computer as SYSTEM, over the client's open request. Rows go to the page; only the activity log line is kept.
    private static void MapWmi(WebApplication app)
    {
        app.MapPost("/api/devices/wmi", async (WmiForm form, HttpContext context, Clients clients, ClientCommands commands, ActivityLog log) =>
        {
            if (Access.RefuseUnless(context, Permissions.SeatsWmi) is { } refused)
            {
                return refused;
            }
            if ((WmiAsk.BadSpace(form.Space) ?? WmiAsk.BadQuery(form.Query)) is { } bad)
            {
                return Results.BadRequest(new { error = bad });
            }
            var ids = (form.Clients ?? []).Where(id => !string.IsNullOrWhiteSpace(id)).Distinct().ToList();
            if (ids.Count == 0)
            {
                return Results.BadRequest(new { error = "Select the computers to query." });
            }
            if (ids.Count > WmiMost)
            {
                return Results.BadRequest(new { error = $"You can query up to {WmiMost} computers at a time." });
            }
            var space = WmiAsk.Space(form.Space);
            var query = form.Query!.Trim();
            var found = ids.Select(id => (Id: id, Client: clients.Find(id) is { } c && DeviceGroups.Sees(context, c) ? c : null)).ToList();
            log.Record(context, "clients", "devices.wmi", $"Ran a WMI query on {Few(found.Where(f => f.Client is not null).Select(f => f.Client!.Computer).ToList())}", "ok", $"{space}: {query}");
            // A computer their roles' level doesn't reach answers with why, like one that's offline.
            var answers = await Task.WhenAll(found.Select(f => f.Client is { } c && !DeviceGroups.Can(context, Permissions.SeatsWmi, c) ? Task.FromResult<(AccountAnswer? Answer, string? Error)>((null, DeviceGroups.Why(context, [c])))
                : AskWmi(f.Client, new AccountOrder { Action = AccountOrder.Wmi, Space = space, Query = query }, commands, context.RequestAborted)));
            return Results.Ok(new
            {
                results = found.Zip(answers, (f, a) => new
                {
                    client = f.Id, computer = f.Client?.Computer ?? "", ok = a.Error is null, error = a.Error,
                    columns = a.Answer?.Columns ?? [], kinds = a.Answer?.Kinds ?? [], rows = a.Answer?.Rows ?? [], more = a.Answer?.More ?? false,
                }),
            });
        });

        // The namespaces and classes in a namespace on one computer, for the class list to pick from.
        app.MapPost("/api/devices/wmi/classes", async (WmiForm form, HttpContext context, Clients clients, ClientCommands commands) =>
        {
            if (Access.RefuseUnless(context, Permissions.SeatsWmi) is { } refused)
            {
                return refused;
            }
            if (WmiAsk.BadSpace(form.Space) is { } bad)
            {
                return Results.BadRequest(new { error = bad });
            }
            var space = WmiAsk.Space(form.Space);
            var one = clients.Find(form.Clients?.FirstOrDefault() ?? "");
            if (one is not null && DeviceGroups.Refuse(context, Permissions.SeatsWmi, [one]) is { } above)
            {
                return above;
            }
            var (answer, error) = await AskWmi(one, new AccountOrder { Action = AccountOrder.WmiClasses, Space = space }, commands, context.RequestAborted);
            return error is not null ? Results.BadRequest(new { error }) : Results.Ok(new { space, spaces = answer!.Spaces ?? [], classes = answer.Classes ?? [] });
        });
    }

    // One computer's answer, or why there's none.
    private static async Task<(AccountAnswer? Answer, string? Error)> AskWmi(Client? c, AccountOrder order, ClientCommands commands, CancellationToken stop)
    {
        if (c is null)
        {
            return (null, "That computer is no longer in Devices.");
        }
        if (c.Approved is null)
        {
            return (null, "The computer is pending approval.");
        }
        if (!Version.TryParse(c.Version, out var v) || v < WmiFrom)
        {
            return (null, $"The client version is {c.Version ?? "too old"}. WMI queries require client {WmiFrom} or later. The client updates automatically.");
        }
        if (!commands.Listening(c.Id))
        {
            return (null, "The client isn't connected.");
        }
        var answer = await commands.Send(c.Id, order, stop);
        if (answer is null)
        {
            return (null, $"The client did not respond within {ClientCommands.Answer.TotalSeconds:0} seconds.");
        }
        return answer.Ok ? (answer, null) : (null, answer.Error ?? "The query failed.");
    }

    // GARAGE-PC, GARAGE-PC and OFFICE-PC, or 5 computers.
    private static string Few(List<string> names) => names.Count switch
    {
        0 => "no computers",
        1 => names[0],
        2 => $"{names[0]} and {names[1]}",
        _ => $"{names.Count} computers",
    };
}

/// <summary>A WMI query: computers, namespace (root\cimv2 if empty) and WQL. The class list takes one computer.</summary>
public sealed record WmiForm(List<string>? Clients, string? Space, string? Query);

public sealed record ScriptForm(string? Id, string? Name, string? About, string? Language, string? Text, int? Minutes);

/// <summary>What to run and where: a library script by id, a typed one (Language, Text), or an action. Count is the answer to the "this affects N computers" check.</summary>
public sealed record RunForm(string? Kind, List<string>? Clients, string? Script = null, string? Language = null, string? Text = null, int? Minutes = null, int? Count = null,
    PrinterForm? Printer = null, List<string>? Apps = null);

public sealed record WorkflowOnForm(bool On);
