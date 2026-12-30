namespace RabbidLab.Server;

public sealed record NetSettingsForm(string? Community);

public sealed record NetEditForm(string? Name, string? Kind);

public sealed record NetIdsForm(List<string>? Ids);

/// <summary>Range is one we scanned before, Scan is what was chosen in Scan now</summary>
public sealed record NetScanForm(string? Range, ScanStep? Scan = null);

public static class NetworkApi
{
    public static void AddNetworkScan(this IServiceCollection services)
    {
        services.AddSingleton<INetProbe, WindowsNetProbe>();
        services.AddSingleton<NetworkScan>();
        services.AddHostedService<NetworkWatch>();
    }

    public static void MapNetworkApi(this WebApplication app)
    {
        app.MapGet("/api/network", Read);
        app.MapGet("/api/network/offer", Offer);

        app.MapPost("/api/network/scan", Scan);
        app.MapPost("/api/network/rescan", Rescan);
        app.MapPost("/api/network/known", Known);
        app.MapPost("/api/network/forget", Forget);
        app.MapPost("/api/network/reset", Reset);
        app.MapPost("/api/network/devices/{id}", Edit);
        app.MapPost("/api/network/settings", Settings);
    }

    private static IResult Bad(string problem) => Results.BadRequest(new { error = problem });

    // every change answers with the whole page
    private static IResult Page(HttpContext context)
    {
        var jobs = context.RequestServices.GetRequiredService<Jobs>().Scanning();
        var scan = context.RequestServices.GetRequiredService<NetworkScan>();
        var covered = ScanSteps.Covered(jobs.Where(job => job.On));
        return Results.Ok(scan.View(Access.Can(context, Permissions.NetworkSettings), covered, new
        {
            any = jobs.Count > 0,
            list = JobPermissions.CanSee(context) ? jobs.Select(job => JobRows.Of(context, job)) : null,
            canMake = Access.Can(context, Permissions.JobsManage) && Access.Can(context, Permissions.NetworkScan),
        }));
    }

    // what the jobs scan, and what Scan now scanned last
    private static IEnumerable<ScanStep> Steps(Jobs jobs, NetworkScan scan)
    {
        var steps = ScanSteps.Of(jobs.Scanning());
        return scan.Chosen is { } chosen ? steps.Append(chosen) : steps;
    }

    private static IResult Read(HttpContext context) =>
        Access.Can(context, Permissions.NetworkView) ? Page(context) : Access.NotAllowed();

    private static async Task<IResult> Offer(
        HttpContext context,
        INetProbe probe,
        DirectoryTools directory,
        NetworkScan scan,
        Jobs jobs,
        CancellationToken stop)
    {
        if (!Access.Can(context, Permissions.NetworkScan))
        {
            return Access.NotAllowed();
        }
        return Results.Ok(await NetworkOffer.Read(probe, directory, Steps(jobs, scan).SelectMany(step => step.Targets), stop));
    }

    private static IResult Scan(NetScanForm form, HttpContext context, NetworkScan scan, Jobs jobs, ActivityLog log)
    {
        if (Access.RefuseUnless(context, Permissions.NetworkScan) is { } refused)
        {
            return refused;
        }
        return string.IsNullOrWhiteSpace(form.Range)
            ? ScanChosen(form.Scan, context, scan, log)
            : ScanRange(form.Range, context, scan, Steps(jobs, scan), log);
    }

    private static IResult ScanChosen(ScanStep? chosen, HttpContext context, NetworkScan scan, ActivityLog log)
    {
        if (chosen?.Targets is not { Count: > 0 })
        {
            return Bad("Choose the ranges to scan.");
        }
        if (ScanSteps.Problem(chosen) is { } problem)
        {
            return Bad(problem);
        }

        var step = ScanSteps.Kept(chosen);
        step.Watch = false; // only a job watches between its runs
        if (!scan.Start(ActivityLog.Who(context), ScanSteps.Ranges(step), ScanSteps.Options(step)))
        {
            return AlreadyRunning();
        }
        scan.Choose(step);
        log.Record(context, "network", "network.scan", $"Scanned {ScanSteps.Label(step.Targets)}", target: ScanSteps.Label(step.Targets));
        return Page(context);
    }

    // one range again, the way it was scanned before
    private static IResult ScanRange(string cidr, HttpContext context, NetworkScan scan, IEnumerable<ScanStep> steps, ActivityLog log)
    {
        var step = steps.FirstOrDefault(step => step.Targets.Any(target => target.Cidr == cidr));
        if (step is null)
        {
            return Bad("That range is no longer scanned. Select Scan now to choose it.");
        }

        var range = ScanSteps.Ranges(step).Where(range => range.Cidr == cidr).ToList();
        if (!scan.Start(ActivityLog.Who(context), range, ScanSteps.Options(step)))
        {
            return AlreadyRunning();
        }
        log.Record(context, "network", "network.scan", $"Scanned {cidr}", target: cidr);
        return Page(context);
    }

    private static IResult AlreadyRunning() => Results.Conflict(new { error = "A scan is already running." });

    private static async Task<IResult> Rescan(NetIdsForm form, HttpContext context, NetworkScan scan)
    {
        if (Access.RefuseUnless(context, Permissions.NetworkScan) is { } refused)
        {
            return refused;
        }
        await scan.Rescan(form.Ids ?? [], context.RequestAborted);
        return Page(context);
    }

    private static IResult Known(NetIdsForm form, HttpContext context, NetworkScan scan)
    {
        if (Access.RefuseUnless(context, Permissions.NetworkScan) is { } refused)
        {
            return refused;
        }
        scan.Known(form.Ids ?? []);
        return Page(context);
    }

    private static IResult Forget(NetIdsForm form, HttpContext context, NetworkScan scan, ActivityLog log)
    {
        if (Access.RefuseUnless(context, Permissions.NetworkScan) is { } refused)
        {
            return refused;
        }
        var removed = scan.Forget(form.Ids ?? []);
        log.Record(context, "network", "network.forget", $"Removed {PlainText.Count(removed, "device", "devices")} from Network");
        return Page(context);
    }

    private static IResult Reset(HttpContext context, NetworkScan scan, ActivityLog log)
    {
        if (Access.RefuseUnless(context, Permissions.NetworkSettings) is { } refused)
        {
            return refused;
        }
        if (scan.Reset() is not { } removed)
        {
            return Results.Conflict(new { error = "A scan is running. Reset Network when it has finished." });
        }
        log.Record(context, "network", "network.reset", $"Reset Network: removed {PlainText.Count(removed, "device", "devices")}");
        return Page(context);
    }

    private static IResult Edit(string id, NetEditForm form, HttpContext context, NetworkScan scan, ActivityLog log)
    {
        if (Access.RefuseUnless(context, Permissions.NetworkScan) is { } refused)
        {
            return refused;
        }
        try
        {
            if (scan.Edit(id, form) is not { } device)
            {
                return Results.NotFound(new { error = "That device is no longer in the list." });
            }
            log.Record(
                context,
                "network",
                "network.edit",
                $"Edited {device.Custom ?? device.Name ?? device.Ip} ({device.Ip}) in Network",
                target: device.Custom ?? device.Name ?? device.Ip);
            return Page(context);
        }
        catch (ToolProblem problem)
        {
            return Bad(problem.Message);
        }
    }

    private static IResult Settings(NetSettingsForm form, HttpContext context, NetworkScan scan, ActivityLog log)
    {
        if (Access.RefuseUnless(context, Permissions.NetworkSettings) is { } refused)
        {
            return refused;
        }
        scan.SetCommunity(form.Community);
        log.Record(context, "network", "network.settings", "Changed the SNMP community Network asks devices with");
        return Page(context);
    }
}
