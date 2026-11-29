using System.Globalization;
using System.Text.RegularExpressions;
using RabbidLab.Shared;

namespace RabbidLab.Server;

/// <summary>
/// The Drives tool on a computer in Devices (the client's Drives.cs): its drives, the disk under each, BitLocker, and the
/// drives each signed-in person has mapped. Looking is a read. Free up space, Check for errors and Eject run on the
/// computer as jobs (in Jobs, with their output); Disconnect runs net use as the person whose drive it is. Each takes a
/// fresh confirmation and is recorded.
/// </summary>
public static partial class DrivesApi
{
    /// <summary>What Free up space can clear: on the Windows drive all of them, on any other drive its Recycle Bin.</summary>
    public static readonly IReadOnlyList<(string Key, string Label)> Parts =
        [("updates", "Windows Update downloads"), ("recycle", "Recycle Bin, every user"), ("temp", "Temporary files"), ("delivery", "Delivery Optimization files")];

    [GeneratedRegex("^[A-Za-z]:$")]
    private static partial Regex Letter();

    public static void MapDrivesApi(this WebApplication app)
    {
        app.MapGet("/api/clients/{id}/tools/drives", async (string id, HttpContext context, Clients clients, ClientCommands commands) =>
        {
            var (_, answer, refused) = await ToolsApi.Ask(context, id, Permissions.Drives, false, new AccountOrder { Action = AccountOrder.Drives }, clients, commands, from: ToolsApi.MoreFrom);
            return refused ?? Results.Ok(new
            {
                drives = (answer!.Rows ?? []).Where(r => r.Count >= 11).Select(r => new
                {
                    drive = r[0], label = r[1], kind = r[2], fs = r[3], bitlocker = r[4], free = Whole(r[5]), size = Whole(r[6]), disk = r[7], health = r[8], user = r[9], path = r[10],
                }),
            });
        });

        app.MapPost("/api/clients/{id}/tools/drives/do", async (string id, DriveForm form, HttpContext context, Clients clients, ClientCommands commands, DeviceJobs jobs, ActivityLog log,
            DeviceActivity activity) =>
        {
            var drive = form.Drive?.Trim().ToUpperInvariant() ?? "";
            if (form.What is not ("clean" or "check" or "eject" or "unmap") || !Letter().IsMatch(drive))
            {
                return Results.BadRequest(new { error = "Select a drive, and what to do with it." });
            }
            // Disconnect: net use, as the person who mapped it, in their own session.
            if (form.What == "unmap")
            {
                var user = form.User?.Trim() ?? "";
                if (user.Length is 0 or > 256)
                {
                    return Results.BadRequest(new { error = "Select whose mapped drive to disconnect." });
                }
                var order = new AccountOrder { Action = AccountOrder.Shell, Query = $"net use {drive} /delete /y", Space = "user", FullName = user };
                var (pc, _, wrong) = await ToolsApi.Ask(context, id, Permissions.Drives, true, order, clients, commands,
                    why => log.Record(context, "clients", "tools.drive.unmap", $"Could not disconnect {drive} for {user} on {why.Computer}", "failed", why.Why), ToolsApi.MoreFrom);
                if (wrong is not null)
                {
                    return wrong;
                }
                log.Record(context, "clients", "tools.drive.unmap", $"Disconnected {drive} for {user} on {pc!.Computer}", "ok", form.Path ?? drive);
                activity.Note(pc.Id, DeviceActivity.Task, "Mapped drive disconnected", $"{drive} for {user}", ToolsApi.By(context));
                return Results.Ok(new { done = true });
            }
            var (c, refused) = ToolsApi.Check(context, id, Permissions.Drives, true, clients, commands, ToolsApi.MoreFrom);
            if (refused is not null)
            {
                return refused;
            }
            var parts = (form.Parts ?? []).Where(p => Parts.Any(x => x.Key == p)).Distinct().ToList();
            if (form.What == "clean" && parts.Count == 0)
            {
                return Results.BadRequest(new { error = "Choose what to clear." });
            }
            var (title, step) = form.What switch
            {
                "clean" => ($"Free up space on {drive}", Clean(drive, parts)),
                "check" => ($"Check {drive} for errors", Check(drive)),
                _ => ($"Eject {drive}", Eject(drive)),
            };
            var job = jobs.Add(ActivityLog.Who(context), DeviceJobs.Script, title, [step], [c!], TimeSpan.FromHours(4));
            log.Record(context, "clients", $"tools.drive.{form.What}", $"{title} on {c!.Computer}", "ok", form.What == "clean" ? string.Join(", ", parts.Select(p => Parts.First(x => x.Key == p).Label)) : drive);
            activity.Note(c.Id, DeviceActivity.Task, title, "Runs as a job.", ToolsApi.By(context));
            return Results.Ok(new { job = job.Id });
        });
    }

    // What was freed is the drive's free space after, less before, as the job's last line says.
    internal static JobStep Clean(string drive, IReadOnlyCollection<string> parts)
    {
        var lines = new List<string> { $"$drive = '{drive}'", "$before = (Get-PSDrive $drive.TrimEnd(':')).Free", "$windows = $env:SystemDrive -eq $drive" };
        if (parts.Contains("recycle"))
        {
            lines.Add("Remove-Item -LiteralPath (Join-Path $drive '$Recycle.Bin') -Recurse -Force -ErrorAction SilentlyContinue; 'Emptied the Recycle Bin.'");
        }
        if (parts.Contains("updates"))
        {
            lines.Add("if ($windows) { Stop-Service wuauserv -Force -ErrorAction SilentlyContinue; Remove-Item \"$env:windir\\SoftwareDistribution\\Download\\*\" -Recurse -Force -ErrorAction SilentlyContinue; Start-Service wuauserv -ErrorAction SilentlyContinue; 'Cleared Windows Update downloads.' }");
        }
        if (parts.Contains("temp"))
        {
            lines.Add("if ($windows) { Remove-Item \"$env:windir\\Temp\\*\" -Recurse -Force -ErrorAction SilentlyContinue; Get-ChildItem \"$env:SystemDrive\\Users\" -Directory -ErrorAction SilentlyContinue | ForEach-Object { Remove-Item (Join-Path $_.FullName 'AppData\\Local\\Temp\\*') -Recurse -Force -ErrorAction SilentlyContinue }; 'Cleared temporary files.' }");
        }
        if (parts.Contains("delivery"))
        {
            lines.Add("if ($windows) { Delete-DeliveryOptimizationCache -Force -ErrorAction SilentlyContinue; 'Cleared Delivery Optimization files.' }");
        }
        lines.Add("$freed = ((Get-PSDrive $drive.TrimEnd(':')).Free - $before) / 1GB");
        lines.Add("'Freed {0:N1} GB on {1}.' -f [Math]::Max(0, $freed), $drive");
        return new JobStep { Title = $"Free up space on {drive}", Language = DeviceScripts.PowerShell, Minutes = 30, Text = DeviceScripts.Clean(string.Join("\n", lines)) };
    }

    // An online scan: the drive stays in use, and nothing is fixed without asking.
    internal static JobStep Check(string drive) => new()
    {
        Title = $"Check {drive} for errors", Language = DeviceScripts.PowerShell, Minutes = 60,
        Text = DeviceScripts.Clean($$"""
            $result = Repair-Volume -DriveLetter '{{drive[0]}}' -Scan -ErrorAction Stop
            if ("$result" -eq 'NoErrorsFound') { 'No errors were found on {{drive}}.' } else { "Windows found problems on {{drive}}: $result. Run Repair-Volume -DriveLetter {{drive[0]}} -OfflineScanAndFix to fix them."; exit 1 }
            """),
    };

    // Taken offline so it can be pulled out, as Safely Remove does.
    internal static JobStep Eject(string drive) => new()
    {
        Title = $"Eject {drive}", Language = DeviceScripts.PowerShell, Minutes = 2,
        Text = DeviceScripts.Clean($$"""
            $volume = Get-CimInstance Win32_Volume -Filter "DriveLetter='{{drive}}'"
            if (-not $volume) { '{{drive}} is not on this computer now.'; exit 1 }
            $done = Invoke-CimMethod -InputObject $volume -MethodName Dismount -Arguments @{ Force = $false; Permanent = $false }
            if ($done.ReturnValue -ne 0) { "{{drive}} is in use and was not ejected (code $($done.ReturnValue))."; exit 1 }
            '{{drive}} was ejected. It can be taken out.'
            """),
    };

    private static long? Whole(string text) => long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : null;
}

/// <summary>clean, check, eject or unmap; the drive (C:); for clean what to clear; for unmap whose drive it is and its share.</summary>
public sealed record DriveForm(string? What, string? Drive, List<string>? Parts = null, string? User = null, string? Path = null);
