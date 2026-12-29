namespace RabbidLab.Server;

// alerts.json from versions that had no alert types yet
public sealed partial class Alerts
{
    /// <summary>times of the old sensor.down and link.down alerts, for sensors that followed them</summary>
    public AlertRule Times(string key)
    {
        var rule = Rule(key);
        return new AlertRule
        {
            Id = "follow",
            Name = "Follows its rule",
            Color = "#8A8FA8",
            After = rule.On ? rule.After : -1,
            Again = rule.On ? rule.Again : 0,
            Back = rule.On && rule.Back,
        };
    }

    /// <summary>the type with exactly these settings, made when there is none</summary>
    public string Match(AlertRule times, IReadOnlyCollection<string> to, string name)
    {
        lock (file.Gate)
        {
            var saved = Read();
            var known = to.Where(channels.Known).ToHashSet();
            var same = saved.Types.FirstOrDefault(type =>
                type.After == times.After && type.Again == times.Again && type.Back == times.Back && known.SetEquals(type.To));
            if (same is not null)
            {
                return same.Id;
            }

            var made = new AlertType
            {
                Id = Ids.New(),
                Name = FreeName(saved, name),
                After = times.After,
                Again = times.Again,
                Back = times.Back,
                To = [.. known],
            };
            saved.Types.Add(made);
            file.Save(saved);
            return made.Id;
        }
    }

    /// <summary>takes over the times and notifications new sensors used to start with, once</summary>
    public void Seed(AlertRule start, List<string> to)
    {
        lock (file.Gate)
        {
            var saved = file.Read();
            if (saved.Seeded)
            {
                return;
            }

            foreach (var key in Keys)
            {
                var rule = saved.Rules.GetValueOrDefault(key) ?? Start(key);
                if (key is SensorDown or LinkDown)
                {
                    rule.On = start.After >= 0;
                    rule.After = Math.Max(0, start.After);
                    rule.Again = start.Again;
                    rule.Back = start.Back;
                }
                rule.To = [.. to];
                saved.Rules[key] = rule;
            }
            saved.Seeded = true;
            saved.Typed = false;
            file.Save(saved);
        }
    }

    // the file, with alert types in it whatever version wrote it
    private AlertsFile Read()
    {
        var saved = file.Read();
        if (saved.Types.Count > 0 && saved.Typed)
        {
            return saved;
        }

        if (saved.Types.Count == 0)
        {
            AddFirstTypes(saved);
        }
        if (!saved.Typed)
        {
            GiveRulesTypes(saved);
            saved.Typed = true;
        }
        file.Save(saved);
        return saved;
    }

    private static void AddFirstTypes(AlertsFile saved)
    {
        var sensors = TypeFrom(saved, SensorDown, "Default");
        saved.Types.Add(sensors);
        saved.StartType = sensors.Id;

        var links = TypeFrom(saved, LinkDown, "Watched links");
        var isSame = links.After == sensors.After && links.Again == sensors.Again && links.Back == sensors.Back;
        if (!isSame || !IsSameTo(links.To, sensors.To))
        {
            saved.Types.Add(links);
        }
    }

    private static AlertType TypeFrom(AlertsFile saved, string key, string name)
    {
        var rule = saved.Rules.GetValueOrDefault(key) ?? Start(key);
        return new AlertType
        {
            Id = Ids.New(),
            Name = name,
            After = Math.Max(0, rule.After),
            Again = rule.Again,
            Back = rule.Back,
            To = [.. rule.To],
        };
    }

    // a rule that sent somewhere gets the type that sends to the same place
    private static void GiveRulesTypes(AlertsFile saved)
    {
        foreach (var key in Keys.Where(key => key is not (SensorDown or LinkDown)))
        {
            var rule = saved.Rules.GetValueOrDefault(key) ?? Start(key);
            if (rule.Type is not null || rule.To.Count == 0)
            {
                continue;
            }

            var type = saved.Types.FirstOrDefault(type => IsSameTo(type.To, rule.To));
            if (type is null)
            {
                type = new AlertType { Id = Ids.New(), Name = FreeName(saved, "Other alerts"), To = [.. rule.To.Distinct()] };
                saved.Types.Add(type);
            }
            rule.Type = type.Id;
            saved.Rules[key] = rule;
        }
    }

    private static bool IsSameTo(List<string> one, List<string> other) => one.ToHashSet().SetEquals(other);

    private static string FreeName(AlertsFile saved, string name)
    {
        var free = name;
        for (var number = 2; saved.Types.Any(type => type.Name.Equals(free, StringComparison.OrdinalIgnoreCase)); number++)
        {
            free = $"{name} {number}";
        }
        return free;
    }
}
