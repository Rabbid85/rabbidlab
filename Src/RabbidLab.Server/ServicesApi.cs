using System.Text.RegularExpressions;
using RabbidLab.Shared;

namespace RabbidLab.Server;

/// <summary>start, stop or restart</summary>
public sealed record ServiceForm(string? Name, string? What);

/// <summary>same as a job keeps them, both empty means every computer</summary>
public sealed record ServicesForm(List<string>? Groups = null, List<string>? Clients = null);

/// <summary>Services on the Tools tab, and the list to select from when a script starts or stops some</summary>
public static partial class ServicesApi
{
    // someone is looking at a spinner, so whoever answers in time is good enough
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(8);
    private const int MaxAsked = 150;

    // for when no computer could be asked
    private static readonly IReadOnlyList<(string Name, string Display)> UsualServices =
    [
        ("BITS", "Background Intelligent Transfer Service"),
        ("CryptSvc", "Cryptographic Services"),
        ("DHCPServer", "DHCP Server"),
        ("DNS", "DNS Server"),
        ("Netlogon", "Netlogon"),
        ("Spooler", "Print Spooler"),
        ("TermService", "Remote Desktop Services"),
        ("LanmanServer", "Server"),
        ("Audiosrv", "Windows Audio"),
        ("msiserver", "Windows Installer"),
        ("Winmgmt", "Windows Management Instrumentation"),
        ("WinRM", "Windows Remote Management (WS-Management)"),
        ("WSearch", "Windows Search"),
        ("W32Time", "Windows Time"),
        ("wuauserv", "Windows Update"),
        ("LanmanWorkstation", "Workstation"),
    ];

    private sealed record Found(string Display, string Name, string Status, string Start, string Computer);

    // Windows makes one per signed-in user, with a new name every time
    [GeneratedRegex("_[0-9a-f]{4,}$")]
    private static partial Regex PerUser();

    public static void MapServicesApi(this WebApplication app)
    {
        app.MapGet("/api/clients/{id}/tools/services", List);
        app.MapPost("/api/clients/{id}/tools/services/do", Change);
        app.MapPost("/api/devices/services", ListForScript);
    }

    private static async Task<IResult> List(string id, HttpContext context, Tools tools)
    {
        var order = new AccountOrder { Action = AccountOrder.Services };
        var (answer, refused) = await tools.On(id, context, Tool.Services).Read(order);
        if (refused is not null)
        {
            return refused;
        }

        var services = Tools.Rows(answer!, 5).Select(row => new
        {
            display = row[0],
            name = row[1],
            status = row[2],
            start = row[3],
            canStop = row[4] == "1",
        });
        return Results.Ok(new { services });
    }

    private static async Task<IResult> Change(string id, ServiceForm form, HttpContext context, Tools tools)
    {
        var name = form.Name?.Trim() ?? "";
        var past = form.What switch
        {
            "start" => "Started",
            "stop" => "Stopped",
            "restart" => "Restarted",
            _ => null,
        };
        if (name.Length is 0 or > 256 || past is null)
        {
            return Results.BadRequest(new { error = "Select a service, and Start, Stop or Restart." });
        }

        var action = $"tools.service.{form.What}";
        var order = new AccountOrder
        {
            Action = AccountOrder.ServiceDo,
            Name = name,
            Query = form.What,
        };
        var computer = tools.On(id, context, Tool.Services);
        var (answer, refused) = await computer.Change(order, why =>
            computer.LogFailure(action, $"Could not {form.What} the service {name} on {computer.Name}", why));
        if (refused is not null)
        {
            return refused;
        }

        var display = answer!.Detail;
        var shownName = string.IsNullOrEmpty(display) || display == name ? name : $"{display} ({name})";
        computer.Log(action, $"{past} the service {shownName} on {computer.Name}");
        computer.Note($"Service {past.ToLowerInvariant()}", $"{shownName}.");
        return Results.Ok(new { status = answer.State, display });
    }

    private static async Task<IResult> ListForScript(ServicesForm form, HttpContext context, Jobs jobs, ClientCommands commands)
    {
        var canUse = Access.Can(context, Permissions.JobsManage)
            || Access.Can(context, Permissions.ScriptsRun)
            || Access.Can(context, Permissions.Workflows);
        if (!canUse)
        {
            return Access.NotAllowed();
        }

        var targets = jobs.Targets(new Job { Groups = form.Groups, Clients = form.Clients })
            .Where(computer => DeviceGroups.Sees(context, computer))
            .ToList();
        var asked = targets
            .Where(computer => CanAsk(context, computer, commands))
            .Take(MaxAsked);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
        timeout.CancelAfter(Wait);
        var answers = await Task.WhenAll(asked.Select(computer => Ask(computer, commands, timeout.Token)));

        var heard = answers.OfType<List<Found>>().ToList();
        return Results.Ok(new
        {
            heard = heard.Count,
            of = targets.Count,
            services = heard.Count > 0 ? Summarize(heard) : Usual(),
        });
    }

    private static bool CanAsk(HttpContext context, Client computer, ClientCommands commands) =>
        Access.Can(context, Permissions.Services)
        && commands.Listening(computer.Id)
        && Tools.Has(computer, Tool.Services)
        && DeviceGroups.Refuse(context, Permissions.Services, [computer]) is null;

    // null when it didn't answer in time
    private static async Task<List<Found>?> Ask(Client computer, ClientCommands commands, CancellationToken stop)
    {
        var order = new AccountOrder { Action = AccountOrder.Services };
        if (await commands.Send(computer.Id, order, stop) is not { Ok: true } answer)
        {
            return null;
        }

        return Tools.Rows(answer, 4)
            .Select(row => new Found(row[0], row[1], row[2], row[3], computer.Computer))
            .Where(service => !PerUser().IsMatch(service.Name))
            .Where(service => !service.Name.StartsWith("RabbidLabClient", StringComparison.OrdinalIgnoreCase))
            .ToList();
    }

    private static IEnumerable<object> Summarize(IEnumerable<List<Found>> heard) => heard
        .SelectMany(services => services)
        .GroupBy(service => service.Name, StringComparer.OrdinalIgnoreCase)
        .OrderBy(service => service.First().Display, StringComparer.OrdinalIgnoreCase)
        .Select(service =>
        {
            var on = service.ToList();
            var stopped = on.Where(each => each.Status != "Running").ToList();
            var only = on.Count == 1 ? on : stopped;
            return new
            {
                name = on[0].Name,
                display = on[0].Display,
                on = on.Count,
                stopped = stopped.Count,
                computer = only.Count == 1 ? only[0].Computer : null,

                // should be running and isn't, probably why they're here
                down = stopped.Any(each => each.Start.StartsWith("Automatic", StringComparison.Ordinal)),
            };
        });

    private static IEnumerable<object> Usual() => UsualServices
        .Select(service => new { name = service.Name, display = service.Display });
}
