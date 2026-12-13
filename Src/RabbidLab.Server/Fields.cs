using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;

namespace RabbidLab.Server;

/// <summary>A field on computers: something to know about one that it can't tell by itself, such as its asset tag or where it stands.</summary>
public sealed class Field
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";

    /// <summary>text, number, date, list, yesno, link or secret. Set when the field is made.</summary>
    public string Kind { get; set; } = Fields.Text;

    /// <summary>The computers it is on: all, or the id of a group (with the groups inside it).</summary>
    public string On { get; set; } = Fields.All;

    /// <summary>A list's choices.</summary>
    public List<string> Options { get; set; } = [];
    public DateTime Created { get; set; }
    public string By { get; set; } = "";
}

public sealed class FieldsFile
{
    public List<Field> Fields { get; set; } = [];

    /// <summary>Each computer's values, by client id, then field id. A secret's value is kept encrypted.</summary>
    public Dictionary<string, Dictionary<string, string>> Values { get; set; } = [];
}

public sealed record FieldForm(string? Id, string? Name, string? Kind, string? On, string[]? Options);

public sealed record FieldValueForm(string? Field, string? Value);

/// <summary>Fields on computers (fields.json): the fields, made in Settings, Devices, and each computer's values, changed on the computer. A secret's value is encrypted here and shown only to roles that may see secret fields.</summary>
public sealed class Fields(DataFolder folder, TimeProvider clock, IDataProtectionProvider protection, DeviceGroups groups)
{
    public const string Text = "text";
    public const string Secret = "secret";
    public const string All = "all";
    public const int Most = 50;
    public const int MostName = 40;
    public const int MostValue = 200;
    public const int MostOptions = 50;
    public const int MostOption = 60;
    private static readonly string[] Kinds = [Text, "number", "date", "list", "yesno", "link", Secret];
    /// <summary>The computers a field is on, in words.</summary>
    public string Where(Field f) => f.On == All ? "every computer" : groups.Find(f.On) is { } g ? g.Name : "a group that was deleted";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private readonly JsonFile<FieldsFile> file = folder.Json<FieldsFile>("fields.json", Json);
    private readonly IDataProtector protector = protection.CreateProtector("RabbidLab.Fields.Secret");

    public IReadOnlyList<Field> List()
    {
        lock (file.Gate)
        {
            return [.. file.Read().Fields];
        }
    }

    /// <summary>Whether a field is on this computer: every computer, or the ones in its group and the groups inside it.</summary>
    public bool IsOn(Field f, Client c) => f.On == All || groups.Holds(f.On, c);

    /// <summary>Makes a field, or changes one: its name, the computers it is on and a list's choices. Its kind stays as it was made. Returns the field, or why not.</summary>
    public (Field? Field, string? Problem) Save(FieldForm form, string by)
    {
        var name = form.Name?.Trim() ?? "";
        if (name.Length is 0 or > MostName)
        {
            return (null, $"A field needs a name of up to {MostName} characters.");
        }
        var options = (form.Options ?? []).Select(o => o?.Trim() ?? "").Where(o => o.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (options.Count > MostOptions || options.Any(o => o.Length > MostOption))
        {
            return (null, $"A list has up to {MostOptions} choices of up to {MostOption} characters each.");
        }
        if ((form.On ?? All) != All && groups.Find(form.On) is null)
        {
            return (null, "A field is on every computer or on one group.");
        }
        lock (file.Gate)
        {
            var f = file.Read();
            var field = f.Fields.FirstOrDefault(x => x.Id == form.Id);
            if (form.Id is { Length: > 0 } && field is null)
            {
                return (null, "That field no longer exists.");
            }
            if (f.Fields.Any(x => x != field && string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase)))
            {
                return (null, $"A field called {name} already exists.");
            }
            if (field is null)
            {
                if (!Kinds.Contains(form.Kind))
                {
                    return (null, "Choose what kind of field it is.");
                }
                if (f.Fields.Count >= Most)
                {
                    return (null, $"There can be up to {Most} fields. Delete one first.");
                }
                field = new Field { Id = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(5)).ToLowerInvariant(), Kind = form.Kind!, Created = clock.GetUtcNow().UtcDateTime, By = by };
                f.Fields.Add(field);
            }
            if (field.Kind == "list" && options.Count == 0)
            {
                return (null, "A list needs at least one choice.");
            }
            (field.Name, field.On, field.Options) = (name, form.On ?? All, field.Kind == "list" ? options : []);
            file.Save(f);
            return (field, null);
        }
    }

    /// <summary>Deletes a field and every computer's value for it.</summary>
    public Field? Delete(string id)
    {
        lock (file.Gate)
        {
            var f = file.Read();
            if (f.Fields.FirstOrDefault(x => x.Id == id) is not { } field)
            {
                return null;
            }
            f.Fields.Remove(field);
            foreach (var values in f.Values.Values)
            {
                values.Remove(id);
            }
            file.Save(f);
            return field;
        }
    }

    /// <summary>A value as it is kept, from what was typed, or why it won't do. Empty clears it.</summary>
    public static (string? Kept, string? Problem) Read(Field field, string? typed)
    {
        var v = typed?.Trim() ?? "";
        if (v.Length == 0)
        {
            return ("", null);
        }
        if (v.Length > MostValue || v.Contains('\n') || v.Contains('\r'))
        {
            return (null, $"{field.Name} takes one line of up to {MostValue} characters.");
        }
        return field.Kind switch
        {
            "number" => double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && double.IsFinite(n) ? (n.ToString(CultureInfo.InvariantCulture), null) : (null, $"{field.Name} is a number."),
            "date" => DateOnly.TryParseExact(v, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _) ? (v, null) : (null, $"{field.Name} is a date."),
            "list" => field.Options.FirstOrDefault(o => string.Equals(o, v, StringComparison.OrdinalIgnoreCase)) is { } option ? (option, null) : (null, $"{v} is not one of the choices for {field.Name}."),
            "yesno" => v.ToLowerInvariant() is "yes" or "no" ? (v.ToLowerInvariant(), null) : (null, $"{field.Name} is yes or no."),
            "link" => Uri.TryCreate(v, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" ? (v, null) : (null, $"{field.Name} is an address that starts with http:// or https://."),
            _ => (v, null),
        };
    }

    /// <summary>Sets a computer's value for a field. Returns the field, what the value was and is (never a secret's), or why not.</summary>
    public (Field? Field, string? Was, string? Now, string? Problem) Set(Client c, string? fieldId, string? typed)
    {
        lock (file.Gate)
        {
            var f = file.Read();
            if (f.Fields.FirstOrDefault(x => x.Id == fieldId) is not { } field || !IsOn(field, c))
            {
                return (null, null, null, "That field is not on this computer.");
            }
            var (kept, problem) = Read(field, typed);
            if (kept is null)
            {
                return (null, null, null, problem);
            }
            if (!f.Values.TryGetValue(c.Id, out var values))
            {
                f.Values[c.Id] = values = [];
            }
            var secret = field.Kind == Secret;
            var was = values.GetValueOrDefault(field.Id);
            if (kept.Length == 0)
            {
                values.Remove(field.Id);
            }
            else
            {
                values[field.Id] = secret ? protector.Protect(kept) : kept;
            }
            if (values.Count == 0)
            {
                f.Values.Remove(c.Id);
            }
            file.Save(f);
            return (field, secret ? null : was, secret ? null : kept, null);
        }
    }

    /// <summary>A computer's secret value for a field, or null when it has none or the field is not secret.</summary>
    public (Field Field, string Value)? Reveal(Client c, string fieldId)
    {
        lock (file.Gate)
        {
            var f = file.Read();
            if (f.Fields.FirstOrDefault(x => x.Id == fieldId) is not { Kind: Secret } field || !f.Values.TryGetValue(c.Id, out var values) || !values.TryGetValue(fieldId, out var kept))
            {
                return null;
            }
            try
            {
                return (field, protector.Unprotect(kept));
            }
            catch (System.Security.Cryptography.CryptographicException)
            {
                return null; // encrypted on another server: typed again, it is kept here
            }
        }
    }

    /// <summary>Every computer's values as the page gets them: a secret says only that it is filled in.</summary>
    public Dictionary<string, Dictionary<string, object>> Shown()
    {
        lock (file.Gate)
        {
            var f = file.Read();
            var secret = f.Fields.Where(x => x.Kind == Secret).Select(x => x.Id).ToHashSet();
            return f.Values.ToDictionary(c => c.Key, c => c.Value.ToDictionary(v => v.Key, v => secret.Contains(v.Key) ? (object) true : v.Value));
        }
    }

    /// <summary>A computer removed from Devices: its values go with it.</summary>
    public void Forget(string clientId)
    {
        lock (file.Gate)
        {
            var f = file.Read();
            if (f.Values.Remove(clientId))
            {
                file.Save(f);
            }
        }
    }
}

/// <summary>Fields on computers: the list for the Devices page and Settings, making and deleting fields, a computer's values, and showing a secret one.</summary>
public static class FieldsApi
{
    public static void MapFieldsApi(this WebApplication app)
    {
        // The fields and every computer's values. A secret's value is not in it: only whether it is filled in.
        app.MapGet("/api/devices/fields", (HttpContext context, Fields fields) =>
            Access.Can(context, Permissions.SeatsView)
                ? Results.Ok(new { fields = fields.List().Select(f => new { id = f.Id, name = f.Name, kind = f.Kind, on = f.On, options = f.Options }), values = Seen(context, fields.Shown()) })
                : Access.NotAllowed());

        app.MapPost("/api/devices/fields", (FieldForm form, HttpContext context, Fields fields, ActivityLog log) =>
        {
            if (Access.RefuseUnless(context, Permissions.SeatsFieldsManage) is { } refused)
            {
                return refused;
            }
            var (field, problem) = fields.Save(form, ActivityLog.Who(context));
            if (field is null)
            {
                return Results.BadRequest(new { error = problem });
            }
            log.Record(context, "clients", form.Id is { Length: > 0 } ? "field.change" : "field.new", form.Id is { Length: > 0 } ? $"Changed the field {field.Name}" : $"Made the field {field.Name}", "ok",
                $"{Kind(field)}, on {fields.Where(field)}");
            return Results.Ok(new { id = field.Id });
        });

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
            log.Record(context, "clients", "field.delete", $"Deleted the field {field.Name}", "ok", "With every computer's value for it");
            return Results.Ok();
        });

        // A computer's value for a field, changed on the computer. A secret is written the same way, and what it was or is now is never logged.
        app.MapPost("/api/clients/{id}/fields", (string id, FieldValueForm form, HttpContext context, Clients clients, Fields fields, ActivityLog log, DeviceActivity activity) =>
        {
            if (Access.RefuseUnless(context, Permissions.SeatsFields) is { } refused)
            {
                return refused;
            }
            if (clients.Find(id) is not { Approved: not null } c)
            {
                return Results.NotFound(new { error = "That computer is no longer in Devices." });
            }
            if (DeviceGroups.Refuse(context, Permissions.SeatsFields, [c]) is { } above)
            {
                return above;
            }
            var (field, was, now, problem) = fields.Set(c, form.Field, form.Value);
            if (field is null)
            {
                return Results.BadRequest(new { error = problem });
            }
            var said = field.Kind == Fields.Secret ? (string.IsNullOrWhiteSpace(form.Value) ? "Cleared" : "Changed")
                : $"{(string.IsNullOrEmpty(was) ? "Empty" : was)} to {(string.IsNullOrEmpty(now) ? "empty" : now)}";
            log.Record(context, "clients", "field.set", $"Changed {field.Name} on {c.Computer}", "ok", said);
            activity.Note(c.Id, DeviceActivity.Task, $"{field.Name} changed", said, ActivityLog.Who(context));
            return Results.Ok();
        });

        // A secret field's value, for roles that may see secret fields on a computer in a group where their level reaches that far. Every time is in the activity log and on the computer's own activity.
        app.MapPost("/api/clients/{id}/fields/{field}/show", (string id, string field, HttpContext context, Clients clients, Fields fields, ActivityLog log, DeviceActivity activity) =>
        {
            if (Access.RefuseUnless(context, Permissions.SeatsFieldsSecret) is { } refused)
            {
                return refused;
            }
            if (clients.Find(id) is not { Approved: not null } c)
            {
                return Results.NotFound(new { error = "That computer is no longer in Devices." });
            }
            if (DeviceGroups.Refuse(context, Permissions.SeatsFieldsSecret, [c]) is { } above)
            {
                return above;
            }
            if (fields.Reveal(c, field) is not var (f, value))
            {
                return Results.NotFound(new { error = "That field is empty on this computer." });
            }
            log.Record(context, "clients", "field.show", $"Viewed {f.Name} on {c.Computer}");
            activity.Note(c.Id, DeviceActivity.Task, $"{f.Name} viewed", "A secret field's value was shown.", ActivityLog.Who(context));
            return Results.Ok(new { value });
        });
    }

    private static string Kind(Field f) => f.Kind switch { "number" => "Number", "date" => "Date", "list" => "List", "yesno" => "Yes or no", "link" => "Link", Fields.Secret => "Secret", _ => "Text" };

    // The values without the computers this person's roles have no level for.
    private static Dictionary<string, Dictionary<string, object>> Seen(HttpContext context, Dictionary<string, Dictionary<string, object>> values)
    {
        var hidden = DeviceGroups.HiddenIds(context);
        return values.Where(v => !hidden.Contains(v.Key)).ToDictionary(v => v.Key, v => v.Value);
    }
}
