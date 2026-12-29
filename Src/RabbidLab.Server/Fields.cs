using System.Globalization;
using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;

namespace RabbidLab.Server;

/// <summary>something to know about a computer that it can't tell by itself, like its asset tag</summary>
public sealed class Field
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";

    /// <summary>text, number, date, list, yesno, link or secret. Never changes after it's made</summary>
    public string Kind { get; set; } = Fields.Text;

    /// <summary>all, or the id of a group</summary>
    public string On { get; set; } = Fields.All;
    public List<string> Options { get; set; } = [];
    public DateTime Created { get; set; }
    public string By { get; set; } = "";
}

public sealed class FieldsFile
{
    public List<Field> Fields { get; set; } = [];

    /// <summary>by computer id, then field id. Secrets are encrypted</summary>
    public Dictionary<string, Dictionary<string, string>> Values { get; set; } = [];
}

public sealed record FieldForm(string? Id, string? Name, string? Kind, string? On, string[]? Options);

/// <summary>what a value was and is now, both null for a secret</summary>
public sealed record FieldChange(Field Field, string? Before, string? After);

/// <summary>fields.json: the fields, and what each computer has filled in</summary>
public sealed class Fields(DataFolder folder, TimeProvider clock, IDataProtectionProvider protection, DeviceGroups groups)
{
    public const string Text = "text";
    public const string Number = "number";
    public const string Date = "date";
    public const string Choice = "list";
    public const string YesNo = "yesno";
    public const string Link = "link";
    public const string Secret = "secret";
    public const string All = "all";

    public const int Most = 50;
    public const int MostName = 40;
    public const int MostValue = 200;
    public const int MostOptions = 50;
    public const int MostOption = 60;

    private static readonly string[] Kinds = [Text, Number, Date, Choice, YesNo, Link, Secret];

    private readonly JsonFile<FieldsFile> file = folder.Json<FieldsFile>("fields.json", JsonStyle.Indented);
    private readonly IDataProtector protector = protection.CreateProtector("RabbidLab.Fields.Secret");

    public IReadOnlyList<Field> List()
    {
        lock (file.Gate)
        {
            return [.. file.Read().Fields];
        }
    }

    /// <summary>where a field is, in words</summary>
    public string Where(Field field)
    {
        if (field.On == All)
        {
            return "every computer";
        }
        return groups.Find(field.On)?.Name ?? "a group that was deleted";
    }

    /// <summary>add a field, or change the one with this id</summary>
    public (Field? Field, string? Problem) Save(FieldForm form, string by)
    {
        var name = form.Name?.Trim() ?? "";
        if (name.Length is 0 or > MostName)
        {
            return (null, $"A field needs a name of up to {MostName} characters.");
        }

        var options = Clean(form.Options);
        if (options.Count > MostOptions || options.Any(o => o.Length > MostOption))
        {
            return (null, $"A list has up to {MostOptions} choices of up to {MostOption} characters each.");
        }

        var on = form.On ?? All;
        if (on != All && groups.Find(on) is null)
        {
            return (null, "A field is on every computer or on one group.");
        }

        lock (file.Gate)
        {
            var saved = file.Read();
            var isNew = string.IsNullOrEmpty(form.Id);
            var field = isNew ? null : saved.Fields.FirstOrDefault(f => f.Id == form.Id);
            if (!isNew && field is null)
            {
                return (null, "That field no longer exists.");
            }
            if (saved.Fields.Any(f => f != field && string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase)))
            {
                return (null, $"A field called {name} already exists.");
            }
            if (isNew && !Kinds.Contains(form.Kind))
            {
                return (null, "Choose what kind of field it is.");
            }
            if (isNew && saved.Fields.Count >= Most)
            {
                return (null, $"There can be up to {Most} fields. Delete one first.");
            }

            field ??= new Field
            {
                Id = Ids.New(),
                Kind = form.Kind!,
                Created = clock.GetUtcNow().UtcDateTime,
                By = by,
            };
            if (field.Kind == Choice && options.Count == 0)
            {
                return (null, "A list needs at least one choice.");
            }

            field.Name = name;
            field.On = on;
            field.Options = field.Kind == Choice ? options : [];
            if (isNew)
            {
                saved.Fields.Add(field);
            }
            file.Save(saved);
            return (field, null);
        }
    }

    private static List<string> Clean(string[]? options) =>
        [.. (options ?? [])
            .Select(o => o?.Trim() ?? "")
            .Where(o => o.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)];

    /// <summary>delete a field, and what every computer had in it</summary>
    public Field? Delete(string id)
    {
        lock (file.Gate)
        {
            var saved = file.Read();
            if (saved.Fields.FirstOrDefault(f => f.Id == id) is not { } field)
            {
                return null;
            }

            saved.Fields.Remove(field);
            foreach (var values in saved.Values.Values)
            {
                values.Remove(id);
            }
            file.Save(saved);
            return field;
        }
    }

    /// <summary>what we'd save for what they typed, or what's wrong with it. Empty clears it</summary>
    public static (string? Value, string? Problem) Read(Field field, string? typed)
    {
        var text = typed?.Trim() ?? "";
        if (text.Length == 0)
        {
            return ("", null);
        }
        if (text.Length > MostValue || text.Contains('\n') || text.Contains('\r'))
        {
            return (null, $"{field.Name} takes one line of up to {MostValue} characters.");
        }

        switch (field.Kind)
        {
            case Number:
                var isNumber = double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
                    && double.IsFinite(number);
                return isNumber ? (number.ToString(CultureInfo.InvariantCulture), null) : (null, $"{field.Name} is a number.");

            case Date:
                var isDate = DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);
                return isDate ? (text, null) : (null, $"{field.Name} is a date.");

            case Choice:
                var option = field.Options.FirstOrDefault(o => string.Equals(o, text, StringComparison.OrdinalIgnoreCase));
                return option is null ? (null, $"{text} is not one of the choices for {field.Name}.") : (option, null);

            case YesNo:
                var answer = text.ToLowerInvariant();
                return answer is "yes" or "no" ? (answer, null) : (null, $"{field.Name} is yes or no.");

            case Link:
                var isLink = Uri.TryCreate(text, UriKind.Absolute, out var address) && address.Scheme is "http" or "https";
                return isLink ? (text, null) : (null, $"{field.Name} is an address that starts with http:// or https://.");

            default:
                return (text, null);
        }
    }

    /// <summary>change one value on one computer</summary>
    public (FieldChange? Change, string? Problem) Set(Client client, string? fieldId, string? typed)
    {
        lock (file.Gate)
        {
            var saved = file.Read();
            var field = saved.Fields.FirstOrDefault(f => f.Id == fieldId);
            if (field is null || (field.On != All && !groups.Holds(field.On, client)))
            {
                return (null, "That field is not on this computer.");
            }

            var (value, problem) = Read(field, typed);
            if (value is null)
            {
                return (null, problem);
            }

            var values = saved.Values.GetValueOrDefault(client.Id) ?? [];
            var before = values.GetValueOrDefault(field.Id);
            var isSecret = field.Kind == Secret;
            if (value.Length == 0)
            {
                values.Remove(field.Id);
            }
            else
            {
                values[field.Id] = isSecret ? protector.Protect(value) : value;
            }

            if (values.Count == 0)
            {
                saved.Values.Remove(client.Id);
            }
            else
            {
                saved.Values[client.Id] = values;
            }
            file.Save(saved);
            return (isSecret ? new FieldChange(field, null, null) : new FieldChange(field, before, value), null);
        }
    }

    /// <summary>a secret in plain text, null when it's empty</summary>
    public (Field Field, string Value)? Reveal(Client client, string fieldId)
    {
        lock (file.Gate)
        {
            var saved = file.Read();
            var field = saved.Fields.FirstOrDefault(f => f.Id == fieldId);
            var encrypted = saved.Values.GetValueOrDefault(client.Id)?.GetValueOrDefault(fieldId);
            if (field?.Kind != Secret || encrypted is null)
            {
                return null;
            }

            try
            {
                return (field, protector.Unprotect(encrypted));
            }
            catch (CryptographicException)
            {
                return null; // encrypted on another server, someone has to type it again
            }
        }
    }

    /// <summary>every value for the page, true for a filled in secret</summary>
    public Dictionary<string, Dictionary<string, object>> Shown()
    {
        lock (file.Gate)
        {
            var saved = file.Read();
            var secrets = saved.Fields.Where(f => f.Kind == Secret).Select(f => f.Id).ToHashSet();
            return saved.Values.ToDictionary(
                computer => computer.Key,
                computer => computer.Value.ToDictionary(v => v.Key, v => secrets.Contains(v.Key) ? true : (object) v.Value));
        }
    }

    /// <summary>the computer was removed, so its values go too</summary>
    public void Forget(string clientId)
    {
        lock (file.Gate)
        {
            var saved = file.Read();
            if (saved.Values.Remove(clientId))
            {
                file.Save(saved);
            }
        }
    }
}
