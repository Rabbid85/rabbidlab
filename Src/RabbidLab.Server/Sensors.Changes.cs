namespace RabbidLab.Server;

public sealed partial class Sensors
{
    /// <summary>null when it was already gone</summary>
    public Sensor? Delete(string id)
    {
        lock (gate)
        {
            if (Find(id) is not { } sensor)
            {
                return null;
            }
            Remove([sensor]);
            return sensor;
        }
    }

    // developer tools sensors that had their 30 seconds
    private void DropExpired()
    {
        var expired = file.Read().Sensors.Where(sensor => sensor.Expires <= Now).ToList();
        if (expired.Count > 0)
        {
            Remove(expired);
        }
    }

    private void Remove(List<Sensor> gone)
    {
        var saved = file.Read();
        var ids = gone.Select(sensor => sensor.Id).ToHashSet();
        saved.Sensors.RemoveAll(sensor => ids.Contains(sensor.Id));
        foreach (var sensor in saved.Sensors)
        {
            if (sensor.DependsOn is not null && ids.Contains(sensor.DependsOn))
            {
                sensor.DependsOn = null;
            }
            if (sensor.PausedWith is not null && ids.Contains(sensor.PausedWith))
            {
                sensor.PausedWith = null;
            }
        }
        file.Save(saved);
        logins.Prune(saved.Sensors);
        foreach (var id in ids)
        {
            ForgetState(id);
        }
    }

    /// <summary>no minutes means until someone resumes it. Also says how many went along with it</summary>
    public (Sensor Sensor, int Others)? Pause(string id, int? minutes, bool dependents)
    {
        lock (gate)
        {
            if (Find(id) is not { } sensor)
            {
                return null;
            }

            DateTime? until = minutes is > 0 ? Now.AddMinutes(minutes.Value) : null;
            var others = dependents ? Behind(id).Where(other => !other.Paused).ToList() : [];
            PauseOne(sensor, until, null);
            foreach (var other in others)
            {
                PauseOne(other, until, sensor);
            }
            file.Save(file.Read());
            return (sensor, others.Count);
        }
    }

    public (Sensor Sensor, int Others)? Resume(string id)
    {
        lock (gate)
        {
            if (Find(id) is not { } sensor)
            {
                return null;
            }

            var others = file.Read().Sensors.Where(other => other.Paused && other.PausedWith == id).ToList();
            ResumeOne(sensor, "Resumed");
            foreach (var other in others)
            {
                ResumeOne(other, "Resumed");
            }
            file.Save(file.Read());
            return (sensor, others.Count);
        }
    }

    private void PauseOne(Sensor sensor, DateTime? until, Sensor? with)
    {
        sensor.Paused = true;
        sensor.PausedUntil = until;
        sensor.PausedWith = with?.Id;
        gathering.Remove(sensor.Id);

        var text = with is null ? "Paused" : $"Paused along with {with.Name}";
        if (until is not null)
        {
            text += $" until {SensorNotes.Local(until.Value)}";
        }
        StateOf(sensor).Log(Now, "pause", text);
        Changed();
    }

    // clean start, an old outage doesn't carry on
    private void ResumeOne(Sensor sensor, string text)
    {
        sensor.Paused = false;
        sensor.PausedUntil = null;
        sensor.PausedWith = null;

        var state = StateOf(sensor);
        state.Checked = null;
        state.Fails = 0;
        state.FailedAt = null;
        state.Alerted = null;
        if (state.Status == "down")
        {
            state.Status = "new";
            state.Since = null;
        }
        state.Log(Now, "resume", text);
        Changed();
    }

    /// <summary>why not, or null</summary>
    public string? MoveTo(string id, string? group)
    {
        lock (gate)
        {
            if (Find(id) is not { } sensor)
            {
                return Gone;
            }

            var saved = file.Read();
            var groups = Known(saved);
            var (name, problem) = Grouping.Join(groups, group);
            if (problem is not null)
            {
                return problem;
            }

            sensor.Group = name;
            saved.Groups = groups;
            file.Save(saved);
            return null;
        }
    }

    /// <summary>which parts its card shows. everyOne does all sensors of its kind</summary>
    public string? ShowOnCard(string id, List<string>? parts, bool everyOne)
    {
        var picked = (parts ?? [])
            .Select(part => part?.Trim() ?? "")
            .Where(part => part.Length is > 0 and <= 40)
            .Distinct()
            .ToList();
        if (picked.Count > MostOnCard)
        {
            return $"A card shows at most {MostOnCard} things.";
        }

        lock (gate)
        {
            if (Find(id) is not { } sensor)
            {
                return Gone;
            }

            var saved = file.Read();
            var sameKind = saved.Sensors.Where(other => other.Kind == sensor.Kind);
            foreach (var other in everyOne ? sameKind : [sensor])
            {
                other.Card = [.. picked];
            }
            file.Save(saved);
            return null;
        }
    }

    /// <summary>one alert for everything that goes down together</summary>
    public string? GatherAlerts(bool isOn, int? seconds)
    {
        if (seconds is not (30 or 60 or 120 or 300))
        {
            return "Select one of the listed times.";
        }

        lock (gate)
        {
            var saved = file.Read();
            saved.Gather = isOn;
            saved.GatherSecs = seconds.Value;
            file.Save(saved);
            return null;
        }
    }

    private static List<string> Known(SensorsFile saved) =>
        Grouping.Known(saved.Groups, saved.Sensors.Select(sensor => sensor.Group));

    public string? AddGroup(string? name) => ChangeGroups(groups => Grouping.Add(groups, name));

    public string? RenameGroup(string? name, string? to) => ChangeGroups(groups =>
    {
        if (Grouping.Rename(groups, name, to, out var old) is { } problem)
        {
            return problem;
        }
        Regroup(old, PlainText.Trimmed(to));
        return null;
    });

    /// <summary>its sensors stay, without a group</summary>
    public string? DeleteGroup(string? name) => ChangeGroups(groups =>
    {
        if (!Grouping.Remove(groups, name, out var old))
        {
            return "Group not found. It may have been deleted.";
        }
        Regroup(old, null);
        return null;
    });

    public void OrderGroups(IReadOnlyList<string>? names)
    {
        lock (gate)
        {
            var saved = file.Read();
            saved.Groups = Grouping.Order(Known(saved), names);
            file.Save(saved);
        }
    }

    private string? ChangeGroups(Func<List<string>, string?> change)
    {
        lock (gate)
        {
            var saved = file.Read();
            var groups = Known(saved);
            if (change(groups) is { } problem)
            {
                return problem;
            }
            saved.Groups = groups;
            file.Save(saved);
            return null;
        }
    }

    private void Regroup(string from, string? to)
    {
        foreach (var sensor in file.Read().Sensors.Where(sensor => Grouping.Same.Equals(sensor.Group, from)))
        {
            sensor.Group = to;
        }
    }
}
