using RabbidLab.Shared;

namespace RabbidLab.Server;

/// <summary>the sensors (sensors.json) and how they're doing (sensor-state.json)</summary>
public sealed partial class Sensors(
    DataFolder folder,
    TimeProvider clock,
    ISensorProbe probe,
    Alerts alerts,
    ILogger<Sensors> log,
    SensorLogins logins,
    Channels channels)
{
    private const int Most = 200;
    private const string HostCpu = "cpu of ";
    private const string Gone = "Sensor not found. It may have been deleted.";

    private readonly JsonFile<SensorsFile> file = folder.Json<SensorsFile>("sensors.json", JsonStyle.Indented);
    private readonly JsonFile<SensorStatesFile> states = folder.Json<SensorStatesFile>("sensor-state.json", JsonStyle.Compact);

    private Lock gate => file.Gate;

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public IReadOnlyList<Sensor> All()
    {
        lock (gate)
        {
            return [.. file.Read().Sensors];
        }
    }

    public bool Has(string id)
    {
        lock (gate)
        {
            return Find(id) is not null;
        }
    }

    // under the lock, all of these
    private Sensor? Find(string? id) => file.Read().Sensors.Find(sensor => sensor.Id == id);

    private SensorState StateOf(Sensor sensor) => StateOf(sensor.Id);

    private SensorState StateOf(string id)
    {
        var all = states.Read().States;
        if (!all.TryGetValue(id, out var state))
        {
            all[id] = state = new SensorState();
        }
        return state;
    }

    private void ForgetState(string id)
    {
        states.Read().States.Remove(id);
        Changed();
    }

    /// <summary>everything the page shows</summary>
    public object View()
    {
        lock (gate)
        {
            DropExpired();
            var saved = file.Read();
            var groups = Known(saved);
            var byId = saved.Sensors.ToDictionary(sensor => sensor.Id);
            var devices = Devices();
            var sorted = saved.Sensors
                .OrderBy(sensor => PlaceOf(sensor, groups))
                .ThenBy(sensor => sensor.Name, Grouping.Same);
            return new
            {
                sensors = sorted.Select(sensor => Row(sensor, byId, devices)).ToList(),
                groups,
                types = alerts.Types(),
                startType = alerts.StartType().Id,
                limits = new { cert = alerts.Rule("sensor.cert").Limit, space = alerts.Rule("sensor.space").Limit },
                gather = new { on = saved.Gather, secs = saved.GatherSecs },
                last = saved.Sensors.Max(sensor => StateOf(sensor).Checked),
            };
        }
    }

    private static int PlaceOf(Sensor sensor, List<string> groups)
    {
        var at = groups.FindIndex(group => Grouping.Same.Equals(group, sensor.Group));
        return at < 0 ? int.MaxValue : at;
    }

    /// <summary>one sensor with its history, null when it's gone</summary>
    public object? Detail(string id)
    {
        lock (gate)
        {
            if (Find(id) is not { } sensor)
            {
                return null;
            }

            var state = StateOf(sensor);
            var devices = Devices();
            return new
            {
                sensor = Row(sensor, file.Read().Sensors.ToDictionary(other => other.Id), devices),
                reading = ReadingOf(sensor, devices),
                up24 = state.Uptime(24),
                up7 = state.Uptime(168),
                samples = state.Recent.ToList(),
                events = state.Events.AsEnumerable().Reverse().ToList(),
                alerted = state.Alerted,
            };
        }
    }

    private object Row(Sensor sensor, Dictionary<string, Sensor> byId, SensorDevices devices)
    {
        var state = StateOf(sensor);
        var parent = DownParent(sensor, byId);
        var times = TimesOf(sensor);
        return new
        {
            sensor.Id,
            sensor.Name,
            sensor.Kind,
            sensor.Target,
            sensor.Port,
            sensor.Server,
            sensor.Expect,
            sensor.Text,
            sensor.Address,
            sensor.WarnDays,
            sensor.Login,
            sensor.Watch,
            sensor.Pin,
            sensor.Product,
            sensor.WarnFree,
            sensor.Value,
            sensor.Oid,
            sensor.Interface,
            sensor.Seat,
            sensor.Service,
            sensor.Drive,
            sensor.Group,
            sensor.Every,
            sensor.Paused,
            sensor.PausedUntil,
            sensor.Link,
            sensor.DownAfter,
            sensor.CertDays,
            sensor.Invert,
            sensor.Timeout,
            sensor.DependsOn,
            sensor.Shows,
            sensor.PartOf,
            device = devices.HeadOf(sensor).Id,
            tags = sensor.Tags ?? [],
            type = sensor.Rule,
            alert = new { times.After, times.Again, times.Back },
            status = StatusOf(sensor, state, parent),
            waits = parent?.Name,
            since = state.Since,
            ms = state.Ms,
            note = state.Note,
            parts = state.Parts,
            reading = ReadingOf(sensor, devices)?.ForPage(),
            readAt = LentFrom(sensor, devices)?.ReadAt ?? state.ReadAt,
            @checked = state.Checked,
            recent = state.Recent.Select(sample => sample.Ms).ToList(),
            series = SeriesOf(sensor, state, devices),
            up7 = state.Uptime(168),
        };
    }

    private DeviceReading? ReadingOf(Sensor sensor, SensorDevices devices) =>
        StateOf(sensor).Reading ?? devices.LentTo(sensor)?.Host.Reading;

    private SensorState? LentFrom(Sensor sensor, SensorDevices devices) =>
        devices.LentTo(sensor) is { } lent ? StateOf(lent.From) : null;

    private Dictionary<string, List<double>> SeriesOf(Sensor sensor, SensorState state, SensorDevices devices)
    {
        var series = state.Series
            .Where(part => !part.Key.StartsWith(HostCpu, StringComparison.Ordinal))
            .ToDictionary(part => part.Key, part => Values(part.Value));
        if (devices.LentTo(sensor) is { } lent
            && StateOf(lent.From).Series.TryGetValue(HostCpu + lent.Host.Name, out var cpu))
        {
            series["cpu"] = Values(cpu);
        }
        return series;
    }

    private static List<double> Values(List<Reading> readings) => [.. readings.Select(reading => reading.Value)];

    private static string StatusOf(Sensor sensor, SensorState state, Sensor? downParent)
    {
        if (sensor.Paused)
        {
            return "paused";
        }
        return downParent is null ? state.Status : "wait";
    }

    /// <summary>saves it, new when there's no id. Gives back the sensor or what's wrong</summary>
    public (Sensor? Sensor, string? Problem) Save(string? id, SensorForm form, string by, bool testing = false)
    {
        var (sensor, problem) = SensorForms.Read(form);
        if (sensor is null)
        {
            return (null, problem);
        }

        lock (gate)
        {
            var saved = file.Read();
            var old = id is null ? null : Find(id);
            if (id is not null && old is null)
            {
                return (null, Gone);
            }
            if (old is null && saved.Sensors.Count >= Most)
            {
                return (null, $"{Product.Title} supports up to {Most} sensors.");
            }

            CarryOver(old, sensor, by);
            sensor.Rule = RuleFor(old, form);
            if (form.DependsOn is not null)
            {
                sensor.DependsOn = Words.Blank(form.DependsOn);
            }
            if (Find(form.PartOf) is not null)
            {
                sensor.PartOf = form.PartOf;
            }
            if (old is null && sensor.Kind == "cert" && form.WarnDays is null)
            {
                sensor.WarnDays = alerts.Rule("sensor.cert").Limit;
            }
            if (testing && DevTools.IsTest(sensor.Target))
            {
                sensor.Expires = Now + DevTools.Lasts;
                sensor.Every = 5;
                sensor.Rule = "none";
            }

            var groups = Known(saved);
            (sensor.Group, problem) = Grouping.Join(groups, form.Group);
            problem ??= CheckLogin(sensor, form) ?? CheckParent(sensor);
            if (problem is not null)
            {
                return (null, problem);
            }

            // last, or a form that gets refused leaves a password behind
            if (UsesTypedLogin(sensor, form))
            {
                sensor.Login = logins.Add(form.NewLogin!, TypedKind(sensor, form.NewLogin!), by);
            }
            saved.Groups = groups;
            Store(saved, old, sensor);
            return (sensor, null);
        }
    }

    private void Store(SensorsFile saved, Sensor? old, Sensor sensor)
    {
        if (old is null)
        {
            saved.Sensors.Add(sensor);
        }
        else
        {
            saved.Sensors[saved.Sensors.IndexOf(old)] = sensor;
        }

        // what the old check found says nothing about the new one
        if (old is not null && !IsSameCheck(old, sensor))
        {
            ForgetState(sensor.Id);
        }
        file.Save(saved);
        logins.Prune(saved.Sensors);
    }

    // what an edit doesn't touch
    private void CarryOver(Sensor? old, Sensor sensor, string by)
    {
        if (old is null)
        {
            sensor.Id = Ids.New();
            sensor.Added = Now;
            sensor.AddedBy = by;
            return;
        }

        sensor.Id = old.Id;
        sensor.Added = old.Added;
        sensor.AddedBy = old.AddedBy;
        sensor.Link = old.Link;
        sensor.Shows = old.Shows;
        sensor.PartOf = old.PartOf;
        sensor.DependsOn = Find(old.DependsOn)?.Id;
        sensor.Paused = old.Paused;
        sensor.PausedUntil = old.PausedUntil;
        sensor.PausedWith = old.PausedWith;
    }

    private string RuleFor(Sensor? old, SensorForm form)
    {
        if (IsRule(form.Rule))
        {
            return form.Rule!;
        }
        return IsRule(old?.Rule) ? old!.Rule : alerts.StartType().Id;
    }

    private bool IsRule(string? rule) => rule == "none" || alerts.Type(rule) is not null;

    private static bool UsesTypedLogin(Sensor sensor, SensorForm form) =>
        form.NewLogin is not null && SensorKinds.SignsIn(sensor.Kind);

    private static string TypedKind(Sensor sensor, LoginForm typed)
    {
        var kinds = SensorKinds.Logins(sensor);
        return kinds.Contains(typed.Kind) ? typed.Kind! : kinds[0];
    }

    private string? CheckLogin(Sensor sensor, SensorForm form)
    {
        if (!SensorKinds.SignsIn(sensor.Kind))
        {
            return null;
        }
        if (form.NewLogin is not null)
        {
            return SensorLogins.Problem(form.NewLogin, TypedKind(sensor, form.NewLogin));
        }
        if (!SensorKinds.Logins(sensor).Contains(logins.KindOf(form.Login)))
        {
            return "Select saved credentials, or enter a username and password.";
        }
        sensor.Login = form.Login;
        return null;
    }

    private string? CheckParent(Sensor sensor)
    {
        if (sensor.DependsOn is null)
        {
            return null;
        }
        if (Find(sensor.DependsOn) is null)
        {
            return "The parent sensor was not found. It may have been deleted.";
        }
        return sensor.DependsOn == sensor.Id || Behind(sensor.Id).Exists(other => other.Id == sensor.DependsOn)
            ? "This would create a circular dependency. The selected sensor already depends on this one."
            : null;
    }

    private static bool IsSameCheck(Sensor old, Sensor sensor) =>
        old.Kind == sensor.Kind
        && old.Target == sensor.Target
        && old.Port == sensor.Port
        && old.Server == sensor.Server
        && old.Expect == sensor.Expect
        && old.Text == sensor.Text
        && old.Address == sensor.Address
        && old.WarnDays == sensor.WarnDays
        && old.CertDays == sensor.CertDays
        && old.Product == sensor.Product
        && old.Invert == sensor.Invert
        && old.Value == sensor.Value
        && old.Oid == sensor.Oid
        && old.Interface == sensor.Interface
        && old.Seat == sensor.Seat
        && old.Service == sensor.Service
        && old.Drive == sensor.Drive;
}
