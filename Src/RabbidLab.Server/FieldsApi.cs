namespace RabbidLab.Server;

public sealed record FieldValueForm(string? Field, string? Value);

/// <summary>the fields themselves, and what's filled in on a computer</summary>
public static class FieldsApi
{
    public static void MapFieldsApi(this WebApplication app)
    {
        app.MapGet("/api/devices/fields", (HttpContext context, Fields fields) =>
            Access.Can(context, Permissions.SeatsView) ? Results.Ok(List(context, fields)) : Access.NotAllowed());

        app.MapPost("/api/devices/fields", (FieldForm form, HttpContext context, Fields fields, ActivityLog log) =>
            Access.RefuseUnless(context, Permissions.SeatsFieldsManage) ?? Save(context, form, fields, log));

        app.MapPost("/api/devices/fields/{id}/delete", (string id, HttpContext context, Fields fields, ActivityLog log) =>
        {
            if (Access.RefuseUnless(context, Permissions.SeatsFieldsManage) is { } refused)
            {
                return refused;
            }
            if (fields.Delete(id) is not { } field)
            {
                return Results.NotFound(new { error = "That field no longer exists." });
            }

            log.Record(
                context,
                "clients",
                "field.delete",
                $"Deleted the field {field.Name}",
                "ok",
                "With every computer's value for it",
                target: field.Name);
            return Results.Ok();
        });

        app.MapPost("/api/clients/{id}/fields", (
            string id,
            FieldValueForm form,
            HttpContext context,
            Clients clients,
            Fields fields,
            ActivityLog log,
            DeviceActivity activity) =>
        {
            var (client, refused) = Find(context, clients, id, Permissions.SeatsFields);
            if (client is null)
            {
                return refused;
            }

            var (change, problem) = fields.Set(client, form.Field, form.Value);
            if (change is null)
            {
                return Results.BadRequest(new { error = problem });
            }

            var name = change.Field.Name;
            var detail = InWords(change, isCleared: string.IsNullOrWhiteSpace(form.Value));
            log.Record(context, "clients", "field.set", $"Changed {name} on {client.Computer}", "ok", detail, target: client.Computer);
            activity.Note(client.Id, DeviceActivity.Task, $"{name} changed", detail, ActivityLog.Who(context));
            return Results.Ok();
        });

        app.MapPost("/api/clients/{id}/fields/{field}/show", (
            string id,
            string field,
            HttpContext context,
            Clients clients,
            Fields fields,
            ActivityLog log,
            DeviceActivity activity) =>
        {
            var (client, refused) = Find(context, clients, id, Permissions.SeatsFieldsSecret);
            if (client is null)
            {
                return refused;
            }
            if (fields.Reveal(client, field) is not var (secret, value))
            {
                return Results.NotFound(new { error = "That field is empty on this computer." });
            }

            var by = ActivityLog.Who(context);
            log.Record(context, "clients", "field.show", $"Viewed {secret.Name} on {client.Computer}", target: client.Computer);
            activity.Note(client.Id, DeviceActivity.Task, $"{secret.Name} viewed", "A secret field's value was shown.", by);
            return Results.Ok(new { value });
        });
    }

    // the computer, or why they can't have it
    private static (Client? Client, IResult Refused) Find(HttpContext context, Clients clients, string id, string permission)
    {
        if (Access.RefuseUnless(context, permission) is { } refused)
        {
            return (null, refused);
        }
        if (clients.Find(id) is not { Approved: not null } client)
        {
            return (null, DeviceGroups.Gone());
        }
        return DeviceGroups.Refuse(context, permission, [client]) is { } above ? (null, above) : (client, Results.Empty);
    }

    private static object List(HttpContext context, Fields fields)
    {
        var hidden = DeviceGroups.HiddenIds(context);
        return new
        {
            fields = fields.List().Select(f => new
            {
                id = f.Id,
                name = f.Name,
                kind = f.Kind,
                on = f.On,
                options = f.Options,
            }),
            values = fields.Shown().Where(v => !hidden.Contains(v.Key)).ToDictionary(),
        };
    }

    private static IResult Save(HttpContext context, FieldForm form, Fields fields, ActivityLog log)
    {
        var (field, problem) = fields.Save(form, ActivityLog.Who(context));
        if (field is null)
        {
            return Results.BadRequest(new { error = problem });
        }

        var detail = $"{KindName(field)}, on {fields.Where(field)}";
        if (string.IsNullOrEmpty(form.Id))
        {
            log.Record(context, "clients", "field.new", $"Made the field {field.Name}", "ok", detail, target: field.Name);
        }
        else
        {
            log.Record(context, "clients", "field.change", $"Changed the field {field.Name}", "ok", detail, target: field.Name);
        }
        return Results.Ok(new { id = field.Id });
    }

    // a secret never gets into the log, before or after
    private static string InWords(FieldChange change, bool isCleared)
    {
        if (change.Field.Kind == Fields.Secret)
        {
            return isCleared ? "Cleared" : "Changed";
        }
        var before = string.IsNullOrEmpty(change.Before) ? "Empty" : change.Before;
        var after = string.IsNullOrEmpty(change.After) ? "empty" : change.After;
        return $"{before} to {after}";
    }

    private static string KindName(Field field) => field.Kind switch
    {
        Fields.Number => "Number",
        Fields.Date => "Date",
        Fields.Choice => "List",
        Fields.YesNo => "Yes or no",
        Fields.Link => "Link",
        Fields.Secret => "Secret",
        _ => "Text",
    };
}
