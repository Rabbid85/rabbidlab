using System.Globalization;

namespace RabbidLab.Server;

/// <summary>the built-in alerts, alert types and quiet hours. Every alert goes out through here</summary>
public sealed partial class Alerts(DataFolder folder, Channels channels, TimeProvider clock)
{
    public const string SensorDown = "sensor.down";
    public const string LinkDown = "link.down";
    public const string Offline = "seat.offline";
    public const string UpdateReady = "update.ready";
    public const string UpdateFailed = "update.failed";
    public const string SignInFailing = "signin.failing";

    private const string PickTime = "Select one of the listed times.";

    /// <summary>in the order the page shows them</summary>
    public static readonly string[] Keys =
    [
        SensorDown,
        "sensor.cert",
        "sensor.space",
        "sensor.hardware",
        LinkDown,
        Offline,
        UpdateReady,
        UpdateFailed,
        SignInFailing,
    ];

    // the same words as built-in-alerts.js, a test checks
    private static readonly Dictionary<string, string> Names = new()
    {
        [SensorDown] = "Sensor down",
        ["sensor.cert"] = "Certificate expiring soon",
        ["sensor.space"] = "Low free space on a pool or drive",
        ["sensor.hardware"] = "Hardware fault (fan, power supply or disk) or memory almost full",
        [LinkDown] = "Link down",
        [Offline] = "Computer stopped checking in",
        [UpdateReady] = "Update available",
        [UpdateFailed] = "Update failed",
        [SignInFailing] = "Repeated failed sign-ins",
    };

    private static readonly int[] AfterTimes = [0, 1, 5, 10, 30, 60];
    private static readonly int[] AgainTimes = [0, 60, 360, 1440];

    private static readonly Dictionary<string, int[]> Reminders = new()
    {
        [SensorDown] = AgainTimes,
        [LinkDown] = AgainTimes,
        ["sensor.cert"] = [0, 1440, 10080],
        ["sensor.space"] = AgainTimes,
        ["sensor.hardware"] = AgainTimes,
    };

    // days left, percent free, failed tries
    private static readonly Dictionary<string, int[]> Limits = new()
    {
        ["sensor.cert"] = [14, 21, 30, 60],
        ["sensor.space"] = [5, 10, 20],
        [SignInFailing] = [3, 5, 10],
    };

    private readonly JsonFile<AlertsFile> file = folder.Json<AlertsFile>("alerts.json", JsonStyle.Indented);

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public static string NameOf(string key) => Names[key];

    /// <summary>a copy, with the notifications of its type</summary>
    public AlertSetting Rule(string key)
    {
        lock (file.Gate)
        {
            var saved = Read();
            var rule = saved.Rules.GetValueOrDefault(key) ?? Start(key);
            var type = saved.Types.FirstOrDefault(type => type.Id == rule.Type);
            return new AlertSetting
            {
                On = rule.On,
                After = rule.After,
                Again = rule.Again,
                Back = rule.Back,
                Limit = rule.Limit,
                Type = type?.Id,
                To = [.. (type?.To ?? rule.To).Where(channels.Known)],
            };
        }
    }

    /// <summary>the answer is why not</summary>
    public string? Save(string key, AlertSettingForm form)
    {
        if (!Keys.Contains(key))
        {
            return "Unknown alert rule.";
        }

        lock (file.Gate)
        {
            var rule = Rule(key);
            if (Change(rule, key, form) is { } problem)
            {
                return problem;
            }

            var saved = Read();
            saved.Rules[key] = rule;
            file.Save(saved);
            return null;
        }
    }

    /// <summary>a deleted notification comes off everything</summary>
    public void Forget(string channel)
    {
        lock (file.Gate)
        {
            var saved = Read();
            var rules = saved.Rules.Values.Count(rule => rule.To.Remove(channel));
            var types = saved.Types.Count(type => type.To.Remove(channel));
            if (rules + types > 0)
            {
                file.Save(saved);
            }
        }
        lock (waiting)
        {
            waiting.Remove(channel);
        }
    }

    public bool IsTold(string kind, string what)
    {
        lock (file.Gate)
        {
            return file.Read().Told.GetValueOrDefault(kind) == what;
        }
    }

    public void SetTold(string kind, string what)
    {
        lock (file.Gate)
        {
            var saved = file.Read();
            saved.Told[kind] = what;
            file.Save(saved);
        }
    }

    /// <summary>computers we already said are offline. Saved, or every restart says it again</summary>
    public HashSet<string> OfflineTold()
    {
        lock (file.Gate)
        {
            return [.. file.Read().OfflineTold];
        }
    }

    public void SetOfflineTold(HashSet<string> ids)
    {
        lock (file.Gate)
        {
            var saved = file.Read();
            if (!ids.SetEquals(saved.OfflineTold))
            {
                saved.OfflineTold = [.. ids];
                file.Save(saved);
            }
        }
    }

    public string? SetQuiet(QuietForm form)
    {
        if (!IsHalfHour(form.From) || !IsHalfHour(form.To))
        {
            return PickTime;
        }

        lock (file.Gate)
        {
            var saved = file.Read();
            saved.QuietOn = form.On ?? saved.QuietOn;
            saved.QuietFrom = form.From ?? saved.QuietFrom;
            saved.QuietTo = form.To ?? saved.QuietTo;
            saved.DownInQuiet = form.DownStillGoes ?? saved.DownInQuiet;
            file.Save(saved);
            return null;
        }
    }

    public bool Quiet(DateTime utc)
    {
        TimeOnly from;
        TimeOnly to;
        lock (file.Gate)
        {
            var saved = file.Read();
            if (!saved.QuietOn || !TryTime(saved.QuietFrom, out from) || !TryTime(saved.QuietTo, out to))
            {
                return false;
            }
        }

        // 22:00 to 07:00 goes past midnight
        var time = TimeOnly.FromDateTime(TimeZoneInfo.Local.ToLocal(utc));
        return from <= to ? time >= from && time < to : time >= from || time < to;
    }

    /// <summary>whether this alert has to wait for quiet hours to end</summary>
    public bool Holds(string key, DateTime utc)
    {
        if (!Quiet(utc))
        {
            return false;
        }
        lock (file.Gate)
        {
            return !file.Read().DownInQuiet || key is not (SensorDown or LinkDown);
        }
    }

    public object View()
    {
        lock (file.Gate)
        {
            var saved = Read();
            return new
            {
                rules = Keys.Where(key => key is not (SensorDown or LinkDown)).ToDictionary(key => key, Rule),
                types = Types(),
                startType = StartType().Id,
                quiet = new
                {
                    on = saved.QuietOn,
                    from = saved.QuietFrom,
                    to = saved.QuietTo,
                    downStillGoes = saved.DownInQuiet,
                    now = Quiet(Now),
                },
            };
        }
    }

    private static AlertSetting Start(string key) => key switch
    {
        SensorDown or LinkDown => new() { After = 5 },
        "sensor.cert" => new() { Limit = 21, Again = 10080, Back = false },
        "sensor.space" => new() { Limit = 10, Again = 1440, Back = false },
        "sensor.hardware" => new() { Again = 1440, Back = false },
        Offline => new() { On = false, Limit = 15 },
        UpdateReady => new() { On = false, Back = false },
        SignInFailing => new() { On = false, Limit = 5, Back = false },
        _ => new() { Back = false },
    };

    private string? Change(AlertSetting rule, string key, AlertSettingForm form)
    {
        if (form.Type is not null && Type(form.Type) is null)
        {
            return TypeGone;
        }

        var isDown = key is SensorDown or LinkDown;
        if (isDown && form.After is { } after)
        {
            if (!AfterTimes.Contains(after))
            {
                return PickTime;
            }
            rule.After = after;
        }
        if (form.Again is { } again && Reminders.TryGetValue(key, out var reminders))
        {
            if (!reminders.Contains(again))
            {
                return PickTime;
            }
            rule.Again = again;
        }
        if (form.Limit is { } limit && Limits.TryGetValue(key, out var limits))
        {
            if (!limits.Contains(limit))
            {
                return "Select one of the listed numbers.";
            }
            rule.Limit = limit;
        }
        if (isDown || key == Offline)
        {
            rule.Back = form.Back ?? rule.Back;
        }

        rule.On = form.On ?? rule.On;
        rule.Type = form.Type ?? rule.Type;
        if (form.To is not null)
        {
            // picked notifications one by one, so it's off its type
            rule.To = [.. form.To.Where(channels.Known).Distinct()];
            rule.Type = form.Type;
        }
        return null;
    }

    private static bool TryTime(string text, out TimeOnly time) =>
        TimeOnly.TryParse(text, CultureInfo.InvariantCulture, out time);

    private static bool IsHalfHour(string? text) =>
        text is null
        || TimeOnly.TryParseExact(text, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) && time.Minute % 30 == 0;
}
