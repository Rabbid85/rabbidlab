using RabbidLab.Shared;

namespace RabbidLab.Server;

/// <summary>Paused false resumes it. Dependents takes everything that depends on it along</summary>
public sealed record PauseForm(bool Paused, int? Minutes = null, bool Dependents = false);

public sealed record MoveForm(string? Group);

/// <summary>Device is any sensor of that device, null takes this one out of it</summary>
public sealed record PartOfForm(string? Device);

public sealed record GatherForm(bool On, int? Secs);

public static class SensorsApi
{
    private const string Gone = "Sensor not found. It may have been deleted.";
    private const int WeekMinutes = 10080;

    public static void MapSensorsApi(this WebApplication app)
    {
        app.MapGet("/api/sensors", List);
        app.MapGet("/api/sensors/{id}", Read);
        app.MapGet("/api/sensors/seats", Computers);
        app.MapGet("/api/sensors/logins", Logins);

        app.MapPost("/api/sensors", Add);
        app.MapPost("/api/sensors/{id}", Change);
        app.MapPost("/api/sensors/try", Try);
        app.MapPost("/api/sensors/gather", Gather);
        app.MapPost("/api/sensors/{id}/delete", Delete);
        app.MapPost("/api/sensors/{id}/pause", Pause);
        app.MapPost("/api/sensors/{id}/test", Test);
        app.MapPost("/api/sensors/{id}/check", Check);
        app.MapPost("/api/sensors/{id}/move", Move);
        app.MapPost("/api/sensors/{id}/device", ChangeDevice);
        app.MapPost("/api/sensors/{id}/partof", PutInDevice);

        app.MapPost("/api/sensors/groups", AddGroup);
        app.MapPost("/api/sensors/groups/rename", RenameGroup);
        app.MapPost("/api/sensors/groups/delete", DeleteGroup);
        app.MapPost("/api/sensors/groups/order", OrderGroups);
    }

    private static IResult NotFound() => Results.NotFound(new { error = Gone });

    private static IResult Bad(string? problem) => Results.BadRequest(new { error = problem });

    private static IResult List(HttpContext context, Sensors sensors) =>
        Access.Can(context, Permissions.SensorsView) ? Results.Ok(sensors.View()) : Access.NotAllowed();

    private static IResult Read(string id, HttpContext context, Sensors sensors)
    {
        if (!Access.Can(context, Permissions.SensorsView))
        {
            return Access.NotAllowed();
        }
        return sensors.Detail(id) is { } detail ? Results.Ok(detail) : NotFound();
    }

    // computers whose client can do a check for us
    private static IResult Computers(HttpContext context, Clients clients, ClientCommands commands)
    {
        if (!Access.Can(context, Permissions.SensorsEdit))
        {
            return Access.NotAllowed();
        }

        var computers = clients.All()
            .Where(client => client.Approved is not null && DeviceGroups.Sees(context, client))
            .OrderBy(client => client.Computer, StringComparer.OrdinalIgnoreCase);
        return Results.Ok(computers.Select(client => new
        {
            client.Id,
            client.Computer,
            connected = commands.Listening(client.Id),
        }));
    }

    private static IResult Logins(HttpContext context, Sensors sensors, SensorLogins logins) =>
        Access.Can(context, Permissions.SensorsEdit) ? Results.Ok(logins.List(sensors.All())) : Access.NotAllowed();

    // you can't check through a computer your roles hide
    private static bool CanUseComputer(HttpContext context, SensorForm form)
    {
        var clients = context.RequestServices.GetRequiredService<Clients>();
        return Words.Blank(form.Seat) is not { } id
            || clients.Find(id) is not { } client
            || DeviceGroups.Sees(context, client);
    }

    private static async Task<IResult> Try(SensorForm form, HttpContext context, Sensors sensors, SettingsStore settings)
    {
        if (Access.RefuseUnless(context, Permissions.SensorsEdit) is { } refused)
        {
            return refused;
        }
        if (!CanUseComputer(context, form))
        {
            return Bad("Select a computer.");
        }

        var (found, problem) = await sensors.Try(form, DevTools.On(settings), context.RequestAborted);
        return found is null ? Bad(problem) : Results.Ok(found);
    }

    private static Task<IResult> Add(
        SensorForm form,
        HttpContext context,
        Sensors sensors,
        ActivityLog log,
        SettingsStore settings) => Save(null, form, context, sensors, log, settings);

    private static Task<IResult> Change(
        string id,
        SensorForm form,
        HttpContext context,
        Sensors sensors,
        ActivityLog log,
        SettingsStore settings) => Save(id, form, context, sensors, log, settings);

    private static async Task<IResult> Save(
        string? id,
        SensorForm form,
        HttpContext context,
        Sensors sensors,
        ActivityLog log,
        SettingsStore settings)
    {
        if (Access.RefuseUnless(context, Permissions.SensorsEdit) is { } refused)
        {
            return refused;
        }
        if (!CanUseComputer(context, form))
        {
            return Bad("Select a computer.");
        }

        var pinned = await PinCertificate(form, context.RequestAborted);
        var (sensor, problem) = sensors.Save(id, pinned, ActivityLog.Who(context), DevTools.On(settings));
        if (sensor is null)
        {
            return Bad(problem);
        }

        if (id is null)
        {
            log.Record(context, "sensors", "sensor.add", $"Added the sensor {sensor.Name}", target: sensor.Name);
        }
        else
        {
            log.Record(context, "sensors", "sensor.change", $"Changed the sensor {sensor.Name}", target: sensor.Name);
        }
        return Results.Ok(sensors.View());
    }

    // saved without Check now, so trust the certificate it has today
    private static async Task<SensorForm> PinCertificate(SensorForm form, CancellationToken stop)
    {
        if (!SensorKinds.HasCertificate(form.Kind) || !string.IsNullOrWhiteSpace(form.Pin))
        {
            return form;
        }
        return SensorForms.Read(form).Sensor is { } sensor
            ? form with { Pin = await DeviceHttp.Peek(SensorKinds.AddressOf(sensor), stop) }
            : form;
    }

    private static IResult Delete(string id, HttpContext context, Sensors sensors, ActivityLog log)
    {
        if (Access.RefuseUnless(context, Permissions.SensorsEdit) is { } refused)
        {
            return refused;
        }
        if (sensors.Delete(id) is not { } gone)
        {
            return NotFound();
        }
        log.Record(context, "sensors", "sensor.delete", $"Deleted the sensor {gone.Name}", target: gone.Name);
        return Results.Ok(sensors.View());
    }

    private static IResult Pause(string id, PauseForm form, HttpContext context, Sensors sensors, ActivityLog log)
    {
        if (Access.RefuseUnless(context, Permissions.SensorsEdit) is { } refused)
        {
            return refused;
        }
        if (form.Minutes is not (null or (>= 1 and <= WeekMinutes)))
        {
            return Bad("A pause can last up to one week.");
        }

        var changed = form.Paused ? sensors.Pause(id, form.Minutes, form.Dependents) : sensors.Resume(id);
        if (changed is not var (sensor, others))
        {
            return NotFound();
        }

        var along = others == 0 ? "" : $" and {PlainText.Count(others, "dependent sensor", "dependent sensors")}";
        if (form.Paused)
        {
            log.Record(
                context,
                "sensors",
                "sensor.pause",
                $"Paused the sensor {sensor.Name}{along}{ForHowLong(form.Minutes)}",
                target: sensor.Name);
        }
        else
        {
            log.Record(context, "sensors", "sensor.resume", $"Resumed the sensor {sensor.Name}{along}", target: sensor.Name);
        }
        return Results.Ok(sensors.View());
    }

    private static string ForHowLong(int? minutes)
    {
        if (minutes is not { } length)
        {
            return "";
        }
        return length % 60 == 0
            ? $" for {PlainText.Count(length / 60, "hour", "hours")}"
            : $" for {PlainText.Count(length, "minute", "minutes")}";
    }

    private static async Task<IResult> Test(string id, HttpContext context, Sensors sensors, ActivityLog log)
    {
        if (Access.RefuseUnless(context, Permissions.SensorsAlerts) is { } refused)
        {
            return refused;
        }

        var (went, failed, problem) = await sensors.TestAlert(id, ActivityLog.Who(context), context.RequestAborted);
        if (problem is not null)
        {
            return Bad(problem);
        }
        log.Record(context, "sensors", "sensor.test", $"Sent a test alert for {NameOf(sensors, id)}", target: NameOf(sensors, id));
        return Results.Ok(new { went, failed });
    }

    private static string NameOf(Sensors sensors, string id) =>
        sensors.All().FirstOrDefault(sensor => sensor.Id == id)?.Name ?? id;

    private static async Task<IResult> Check(string id, HttpContext context, Sensors sensors)
    {
        if (Access.RefuseUnless(context, Permissions.SensorsEdit) is { } refused)
        {
            return refused;
        }
        return await sensors.CheckNow(id, context.RequestAborted) ? Results.Ok(sensors.View()) : NotFound();
    }

    private static IResult Move(string id, MoveForm form, HttpContext context, Sensors sensors)
    {
        if (Access.RefuseUnless(context, Permissions.SensorsEdit) is { } refused)
        {
            return refused;
        }
        return sensors.MoveTo(id, form.Group) is { } problem ? Bad(problem) : Results.Ok(sensors.View());
    }

    private static IResult ChangeDevice(string id, DeviceForm form, HttpContext context, Sensors sensors, ActivityLog log)
    {
        if (Access.RefuseUnless(context, Permissions.SensorsEdit) is { } refused)
        {
            return refused;
        }
        if (sensors.ChangeDevice(id, form) is { } problem)
        {
            return Bad(problem);
        }

        var also = form.Same ? " and what every device like it shows" : "";
        log.Record(context, "sensors", "sensor.device", $"Changed the device {form.Name}{also}", target: form.Name);
        return Results.Ok(sensors.View());
    }

    private static IResult PutInDevice(string id, PartOfForm form, HttpContext context, Sensors sensors, ActivityLog log)
    {
        if (Access.RefuseUnless(context, Permissions.SensorsEdit) is { } refused)
        {
            return refused;
        }
        if (sensors.PutInDevice(id, form.Device) is { } problem)
        {
            return Bad(problem);
        }

        var name = NameOf(sensors, id);
        var title = form.Device is null
            ? $"Took the sensor {name} out of its device"
            : $"Put the sensor {name} in the device of {NameOf(sensors, form.Device)}";
        log.Record(context, "sensors", "sensor.device", title, target: name);
        return Results.Ok(sensors.View());
    }

    private static IResult Gather(GatherForm form, HttpContext context, Sensors sensors, ActivityLog log)
    {
        if (Access.RefuseUnless(context, Permissions.SensorsAlerts) is { } refused)
        {
            return refused;
        }
        if (sensors.GatherAlerts(form.On, form.Secs) is { } problem)
        {
            return Bad(problem);
        }

        var window = form.Secs < 60 ? $"{form.Secs}-second" : $"{form.Secs / 60}-minute";
        log.Record(context, "sensors", "sensor.gather", form.On
            ? $"Enabled Gather alerts with a {window} window"
            : "Disabled Gather alerts");
        return Results.Ok(sensors.View());
    }

    private static IResult AddGroup(GroupForm form, HttpContext context, Sensors sensors) =>
        ChangeGroups(context, () => sensors.AddGroup(form.Name), "sensor.group.add", $"Created the sensor group {form.Name?.Trim()}");

    private static IResult RenameGroup(GroupForm form, HttpContext context, Sensors sensors)
    {
        var text = $"Renamed the sensor group {form.Name?.Trim()} to {form.To?.Trim()}";
        return ChangeGroups(context, () => sensors.RenameGroup(form.Name, form.To), "sensor.group.rename", text);
    }

    private static IResult DeleteGroup(GroupForm form, HttpContext context, Sensors sensors) =>
        ChangeGroups(context, () => sensors.DeleteGroup(form.Name), "sensor.group.delete", $"Deleted the sensor group {form.Name?.Trim()}");

    private static IResult OrderGroups(GroupForm form, HttpContext context, Sensors sensors) =>
        ChangeGroups(context, () =>
        {
            sensors.OrderGroups(form.Names);
            return null;
        }, "sensor.group.order", "Reordered the sensor groups");

    private static IResult ChangeGroups(HttpContext context, Func<string?> change, string action, string text)
    {
        if (Access.RefuseUnless(context, Permissions.SensorsEdit) is { } refused)
        {
            return refused;
        }
        if (change() is { } problem)
        {
            return Bad(problem);
        }

        var services = context.RequestServices;
        services.GetRequiredService<ActivityLog>().Record(context, "sensors", action, text);
        return Results.Ok(services.GetRequiredService<Sensors>().View());
    }
}
