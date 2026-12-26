using System.Text.RegularExpressions;
using RabbidLab.Shared;

namespace RabbidLab.Server;

/// <summary>The services to select from when a script restarts, starts, stops or sets some: what the computers it runs on have now, asked over their clients' open requests. A read, for whoever may manage services there.</summary>
public static partial class ServicesApi
{
    /// <summary>How long the list waits for computers, and how many it asks. The rest aren't in the counts.</summary>
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(8);
    private const int Most = 150;

    // Shown when no computer could be asked: services most computers have, by name.
    private static readonly IReadOnlyList<(string Name, string Display)> Common =
    [
        ("BITS", "Background Intelligent Transfer Service"), ("CryptSvc", "Cryptographic Services"), ("DHCPServer", "DHCP Server"), ("DNS", "DNS Server"), ("Netlogon", "Netlogon"), ("Spooler", "Print Spooler"),
        ("TermService", "Remote Desktop Services"), ("LanmanServer", "Server"), ("W32Time", "Windows Time"), ("Audiosrv", "Windows Audio"), ("msiserver", "Windows Installer"),
        ("Winmgmt", "Windows Management Instrumentation"), ("WinRM", "Windows Remote Management (WS-Management)"), ("WSearch", "Windows Search"), ("wuauserv", "Windows Update"), ("LanmanWorkstation", "Workstation"),
    ];

    // Windows makes these for each person who signs in, with a different name every time.
    [GeneratedRegex("_[0-9a-f]{4,}$")]
    private static partial Regex PerUser();

    public static void MapServicesApi(this WebApplication app)
    {
        app.MapPost("/api/devices/services", async (ServicesForm form, HttpContext context, Clients clients, ClientCommands commands, DeviceGroups groups) =>
        {
            if (!Access.Can(context, Permissions.JobsManage) && !Access.Can(context, Permissions.ScriptsRun) && !Access.Can(context, Permissions.Workflows))
            {
                return Access.NotAllowed();
            }
            var ids = form.Clients?.ToHashSet();
            var on = clients.All().Where(c => c.Approved is not null && DeviceGroups.Sees(context, c)
                && (ids is not null ? ids.Contains(c.Id) : string.IsNullOrEmpty(form.Group) || groups.Holds(form.Group, c))).ToList();
            List<Client> ask = !Access.Can(context, Permissions.Services) ? []
                : [.. on.Where(c => commands.Listening(c.Id) && Version.TryParse(c.Version, out var v) && v >= ToolsApi.From && DeviceGroups.Refuse(context, Permissions.Services, [c]) is null).Take(Most)];
            using var enough = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
            enough.CancelAfter(Wait);
            var answers = await Task.WhenAll(ask.Select(async c => (c.Computer, Answer: await commands.Send(c.Id, new AccountOrder { Action = AccountOrder.Services }, enough.Token))));
            var heard = answers.Where(a => a.Answer is { Ok: true }).ToList();
            var found = heard.SelectMany(a => (a.Answer!.Rows ?? []).Where(r => r.Count >= 4 && !PerUser().IsMatch(r[1]) && !r[1].StartsWith("RabbidLabClient", StringComparison.OrdinalIgnoreCase))
                .Select(r => (Display: r[0], Name: r[1], Running: r[2] == "Running", Start: r[3], a.Computer)));
            var services = found.GroupBy(s => s.Name, StringComparer.OrdinalIgnoreCase).Select(g =>
            {
                var stopped = g.Where(s => !s.Running).ToList();
                return new
                {
                    name = g.First().Name,
                    display = g.First().Display,
                    on = g.Count(),
                    stopped = stopped.Count,
                    // The computer's name when there is only one to name.
                    computer = g.Count() == 1 ? g.First().Computer : stopped.Count == 1 ? stopped[0].Computer : null,
                    // Set to start by itself and stopped somewhere: likely what someone came for.
                    down = stopped.Any(s => s.Start.StartsWith("Automatic", StringComparison.Ordinal)),
                };
            }).OrderBy(s => s.display, StringComparer.OrdinalIgnoreCase).ToList();
            return Results.Ok(new
            {
                heard = heard.Count,
                of = on.Count,
                services = heard.Count > 0 ? services.Cast<object>() : Common.OrderBy(c => c.Display, StringComparer.OrdinalIgnoreCase).Select(c => new { name = c.Name, display = c.Display }),
            });
        });
    }
}

/// <summary>The computers to list services of: these ones, or a group's and the groups inside it. Neither means every computer.</summary>
public sealed record ServicesForm(string? Group = null, List<string>? Clients = null);
