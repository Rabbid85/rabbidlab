namespace RabbidLab.Server;

/// <summary>Every 15 minutes, checks that the devices found by scan jobs set to watch them still answer, and reads the toner and other supplies of the printers among them.</summary>
public sealed class NetworkWatch(Jobs jobs, NetworkScan scan, PrinterDevices printers, ILogger<NetworkWatch> logger) : BackgroundService
{
    public static readonly TimeSpan Every = TimeSpan.FromMinutes(15);

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(Every, stop);
                await Once(stop);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception e)
            {
                logger.LogWarning(e, "Could not check the watched network devices");
            }
        }
    }

    /// <summary>One check of every watched device.</summary>
    public async Task Once(CancellationToken stop)
    {
        var watched = ScanSteps.Of(jobs.Scanning().Where(j => j.On)).Where(s => s.Watch).SelectMany(s => s.Targets).Select(t => t.Cidr).ToHashSet();
        var answered = await scan.Check(watched, stop);
        if (answered.Count == 0)
        {
            return;
        }
        var (read, _) = await printers.Read(answered.Select(p => p.Ip), again: false, stop);
        foreach (var printer in answered)
        {
            if (read.FirstOrDefault(r => r.Ip == printer.Ip) is { Answered: true } said)
            {
                scan.Supplies(printer.Id, said.Supplies);
            }
        }
    }
}

public static class NetworkApi
{
    public static void AddNetworkScan(this IServiceCollection services)
    {
        services.AddSingleton<INetProbe, WindowsNetProbe>();
        services.AddSingleton<NetworkScan>();
        services.AddHostedService<NetworkWatch>();
    }

    /// <summary>What the Network page reads: everything found, the ranges the turned-on scan jobs cover, how a scan is going, and the scan jobs themselves.</summary>
    private static object Page(HttpContext context)
    {
        var jobs = context.RequestServices.GetRequiredService<Jobs>();
        var scanning = jobs.Scanning();
        var seesJobs = Access.Can(context, Permissions.JobsView) || Access.Can(context, Permissions.JobsManage);
        return context.RequestServices.GetRequiredService<NetworkScan>().View(Access.Can(context, Permissions.NetworkSettings), ScanSteps.Covered(scanning.Where(j => j.On)),
            new
            {
                any = scanning.Count > 0,
                list = seesJobs ? scanning.Select(j => JobsApi.Row(context, j)) : null,
                canMake = Access.Can(context, Permissions.JobsManage) && Access.Can(context, Permissions.NetworkScan),
            });
    }

    // What the scan jobs scan, and what Scan now scanned last.
    private static IEnumerable<ScanStep> Steps(Jobs jobs, NetworkScan scan) => ScanSteps.Of(jobs.Scanning()).Concat(scan.Chosen is { } chosen ? [chosen] : []);

    public static void MapNetworkApi(this WebApplication app)
    {
        // Everything found on the network, the ranges the scan jobs cover, how a scan is going, and the scan jobs.
        app.MapGet("/api/network", (HttpContext context) => Access.Can(context, Permissions.NetworkView) ? Results.Ok(Page(context)) : Access.NotAllowed());

        // Scan now scans the ranges chosen for it, once and without a job. A range's own button scans that range now, with the settings it was last chosen with.
        app.MapPost("/api/network/scan", (NetScanForm form, HttpContext context, NetworkScan scan, Jobs jobs, ActivityLog log) =>
        {
            if (Access.RefuseUnless(context, Permissions.NetworkScan) is { } refused)
            {
                return refused;
            }
            var one = !string.IsNullOrWhiteSpace(form.Range);
            if (!one && (form.Scan is null || form.Scan.Targets.Count == 0))
            {
                return Results.BadRequest(new { error = "Choose the ranges to scan." });
            }
            if (!one && ScanSteps.Problem(form.Scan) is { } problem)
            {
                return Results.BadRequest(new { error = problem });
            }
            var step = one ? Steps(jobs, scan).FirstOrDefault(s => s.Targets.Any(t => t.Cidr == form.Range)) : ScanSteps.Kept(form.Scan!);
            if (step is null)
            {
                return Results.BadRequest(new { error = "That range is no longer scanned. Select Scan now to choose it." });
            }
            if (!scan.Start(ActivityLog.Who(context), ScanSteps.Ranges(step).Where(r => !one || r.Cidr == form.Range).ToList(), ScanSteps.Options(step)))
            {
                return Results.Conflict(new { error = "A scan is already running." });
            }
            if (!one)
            {
                step.Watch = false; // only a job watches between its runs
                scan.Choose(step);
            }
            log.Record(context, "network", "network.scan", $"Scanned {(one ? form.Range : ScanSteps.Label(step.Targets))}");
            return Results.Ok(Page(context));
        });

        // The ranges a scan can choose from: this server's own networks (a VPN connection marked), each Active Directory site's subnets, and ranges typed in before.
        app.MapGet("/api/network/offer", async (HttpContext context, INetProbe probe, DirectoryTools directory, NetworkScan scan, Jobs jobs, CancellationToken stop) =>
        {
            if (!Access.Can(context, Permissions.NetworkScan))
            {
                return Access.NotAllowed();
            }
            string? siteProblem = null;
            List<AdSite> sites = [];
            try
            {
                sites = await directory.SiteSubnets(stop);
            }
            catch (ToolProblem e)
            {
                siteProblem = e.Message;
            }
            var typed = Steps(jobs, scan).SelectMany(s => s.Targets).Where(t => t.Site is null).DistinctBy(t => t.Cidr).ToList();
            object Range(string cidr, string name, string? from, bool vpn = false) => new { cidr = NetworkScan.Normal(cidr) ?? cidr, name, size = NetworkScan.Size(cidr), from, vpn, scannable = NetworkScan.Normal(cidr) is not null };
            return Results.Ok(new
            {
                server = Environment.MachineName,
                groups = new[] { new { key = "This server", about = $"{Environment.MachineName}'s own networks", ranges = probe.LocalNetworks().Select(n => Range(n.Cidr, n.Name, n.From, n.Vpn)).ToList() } }
                    .Concat(sites.Select(s => new { key = s.Name, about = s.About ?? "Active Directory site", ranges = s.Subnets.Select(n => Range(n.Cidr, n.About ?? n.Cidr, $"Active Directory site {s.Name}")).ToList() }))
                    .Concat(typed.Count == 0 ? [] : [new { key = ScanSteps.TypedGroup, about = "Typed in by hand", ranges = typed.Select(t => Range(t.Cidr, t.Name, "Typed in")).ToList() }]),
                siteProblem,
            });
        });

        app.MapPost("/api/network/rescan", async (NetIdsForm form, HttpContext context, NetworkScan scan) =>
        {
            if (Access.RefuseUnless(context, Permissions.NetworkScan) is { } refused)
            {
                return refused;
            }
            await scan.Rescan(form.Ids ?? [], context.RequestAborted);
            return Results.Ok(Page(context));
        });

        app.MapPost("/api/network/known", (NetIdsForm form, HttpContext context, NetworkScan scan) =>
        {
            if (Access.RefuseUnless(context, Permissions.NetworkScan) is { } refused)
            {
                return refused;
            }
            scan.Known(form.Ids ?? []);
            return Results.Ok(Page(context));
        });

        app.MapPost("/api/network/forget", (NetIdsForm form, HttpContext context, NetworkScan scan, ActivityLog log) =>
        {
            if (Access.RefuseUnless(context, Permissions.NetworkScan) is { } refused)
            {
                return refused;
            }
            scan.Forget(form.Ids ?? []);
            log.Record(context, "network", "network.forget", $"Removed {form.Ids?.Count ?? 0} devices from Network");
            return Results.Ok(Page(context));
        });

        app.MapPost("/api/network/reset", (HttpContext context, NetworkScan scan, ActivityLog log) =>
        {
            if (Access.RefuseUnless(context, Permissions.NetworkSettings) is { } refused)
            {
                return refused;
            }
            if (scan.Reset() is not { } removed)
            {
                return Results.Conflict(new { error = "A scan is running. Reset Network when it has finished." });
            }
            log.Record(context, "network", "network.reset", $"Reset Network: removed {removed} devices");
            return Results.Ok(Page(context));
        });

        app.MapPost("/api/network/devices/{id}", (string id, NetEditForm form, HttpContext context, NetworkScan scan, ActivityLog log) =>
        {
            if (Access.RefuseUnless(context, Permissions.NetworkScan) is { } refused)
            {
                return refused;
            }
            try
            {
                var d = scan.Edit(id, form);
                if (d is null)
                {
                    return Results.NotFound(new { error = "That device is no longer in the list." });
                }
                log.Record(context, "network", "network.edit", $"Edited {d.Custom ?? d.Name ?? d.Ip} ({d.Ip}) in Network");
                return Results.Ok(Page(context));
            }
            catch (ToolProblem e)
            {
                return Results.BadRequest(new { error = e.Message });
            }
        });

        app.MapPost("/api/network/settings", (NetSettingsForm form, HttpContext context, NetworkScan scan, ActivityLog log) =>
        {
            if (Access.RefuseUnless(context, Permissions.NetworkSettings) is { } refused)
            {
                return refused;
            }
            scan.SetCommunity(form.Community);
            log.Record(context, "network", "network.settings", "Changed the SNMP community Network asks devices with");
            return Results.Ok(Page(context));
        });
    }
}
