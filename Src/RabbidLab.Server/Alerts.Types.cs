namespace RabbidLab.Server;

public sealed partial class Alerts
{
    private const int MostTypes = 20;
    private const string TypeGone = "Alert type not found. It may have been deleted.";

    /// <summary>in the order they were made</summary>
    public List<AlertType> Types()
    {
        lock (file.Gate)
        {
            return [.. Read().Types.Select(Copy)];
        }
    }

    public AlertType? Type(string? id)
    {
        lock (file.Gate)
        {
            return Read().Types.FirstOrDefault(type => type.Id == id) is { } type ? Copy(type) : null;
        }
    }

    /// <summary>the one new sensors and links start with</summary>
    public AlertType StartType()
    {
        lock (file.Gate)
        {
            var saved = Read();
            return Copy(saved.Types.FirstOrDefault(type => type.Id == saved.StartType) ?? saved.Types[0]);
        }
    }

    public static AlertRule TimesOf(AlertType type) => new()
    {
        Id = type.Id,
        Name = type.Name,
        Color = "#8A8FA8",
        After = type.After,
        Again = type.Again,
        Back = type.Back,
    };

    /// <summary>no id adds one. newId is for imports, so what points at it still finds it</summary>
    public (AlertType? Type, string? Problem) SaveType(string? id, AlertTypeForm form, string? newId = null)
    {
        var name = form.Name?.Trim() ?? "";
        if (Problem(name, form) is { } problem)
        {
            return (null, problem);
        }

        lock (file.Gate)
        {
            var saved = Read();
            if (saved.Types.Any(one => one.Id != id && one.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
            {
                return (null, $"An alert type named {name} already exists. Enter a different name.");
            }

            var type = saved.Types.FirstOrDefault(one => one.Id == id);
            if (id is not null && type is null)
            {
                return (null, TypeGone);
            }
            if (type is null)
            {
                if (saved.Types.Count >= MostTypes)
                {
                    return (null, $"{Product.Title} supports up to {MostTypes} alert types.");
                }
                type = new AlertType { Id = newId ?? Ids.New() };
                saved.Types.Add(type);
            }

            type.Name = name;
            type.After = form.After!.Value;
            type.Again = form.Again!.Value;
            type.Back = form.Back ?? true;
            type.To = [.. (form.To ?? []).Where(channels.Known).Distinct()];
            if (form.Start == true)
            {
                saved.StartType = type.Id;
            }
            file.Save(saved);
            return (Copy(type), null);
        }
    }

    /// <summary>what used it moves to the type new sensors start with, that's the answer</summary>
    public (string? MovedTo, string? Problem) DeleteType(string id)
    {
        lock (file.Gate)
        {
            var saved = Read();
            if (saved.Types.All(type => type.Id != id))
            {
                return (null, TypeGone);
            }
            if (saved.Types.Count == 1)
            {
                return (null, "You cannot delete the only alert type. Create another one first.");
            }

            saved.Types.RemoveAll(type => type.Id == id);
            if (saved.Types.All(type => type.Id != saved.StartType))
            {
                saved.StartType = saved.Types[0].Id;
            }
            foreach (var rule in saved.Rules.Values.Where(rule => rule.Type == id))
            {
                rule.Type = saved.StartType;
            }
            file.Save(saved);
            return (saved.StartType, null);
        }
    }

    private static string? Problem(string name, AlertTypeForm form)
    {
        if (name.Length == 0)
        {
            return "Enter a name, such as Critical, Normal or Office hours. Sensors and links select the alert type by this name.";
        }
        if (name.Length > 40)
        {
            return "Names can be up to 40 characters.";
        }
        var isListed = form.After is { } after && AfterTimes.Contains(after) && form.Again is { } again && AgainTimes.Contains(again);
        return isListed ? null : PickTime;
    }

    private AlertType Copy(AlertType type) => new()
    {
        Id = type.Id,
        Name = type.Name,
        After = type.After,
        Again = type.Again,
        Back = type.Back,
        To = [.. type.To.Where(channels.Known)],
    };
}
