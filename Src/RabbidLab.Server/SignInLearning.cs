namespace RabbidLab.Server;

/// <summary>what one account usually does</summary>
public sealed class LearnedAccount
{
    public DateTime First { get; set; }

    /// <summary>computer to when it was last used</summary>
    public Dictionary<string, DateTime> Places { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>sign-ins for each hour of the day</summary>
    public int[] Hours { get; set; } = new int[24];
}

public sealed class LearningFile
{
    /// <summary>7, 14 or 30 days of watching before anything counts as unusual</summary>
    public int Days { get; set; } = 14;
    public Dictionary<string, LearnedAccount> Accounts { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>learns which computers and hours are normal for an account, so the odd one stands out</summary>
public sealed class SignInLearning(DataFolder folder, TimeProvider clock)
{
    private static readonly TimeSpan SaveEvery = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan Forget = TimeSpan.FromDays(90);
    private const int EnoughSignIns = 20;

    private readonly JsonFile<LearningFile> file = folder.Json<LearningFile>("signin-learning.json", JsonStyle.Compact);
    private DateTime saved;

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public int Days
    {
        get
        {
            lock (file.Gate)
            {
                return file.Read().Days;
            }
        }
    }

    /// <summary>remembers a sign-in. The answer is what was odd about it: new, hours, both or null</summary>
    public string? See(string name, string place, DateTime at)
    {
        lock (file.Gate)
        {
            var learned = file.Read();
            if (!learned.Accounts.TryGetValue(name, out var account))
            {
                account = new LearnedAccount { First = at };
                learned.Accounts[name] = account;
            }

            // the DCs don't hand these over in order
            if (at < account.First)
            {
                account.First = at;
            }

            var hour = TimeZoneInfo.Local.ToLocal(at).Hour;
            var odd = Odd(account, place, at, hour, TimeSpan.FromDays(learned.Days));

            if (!account.Places.TryGetValue(place, out var last) || at > last)
            {
                account.Places[place] = at;
            }
            account.Hours[hour]++;
            return odd;
        }
    }

    /// <summary>every few minutes at most, a busy DC would have us writing all day</summary>
    public void Save(bool force = false)
    {
        lock (file.Gate)
        {
            if (!force && Now - saved < SaveEvery)
            {
                return;
            }

            var learned = file.Read();
            var tooOld = Now - Forget;
            foreach (var account in learned.Accounts.Values)
            {
                foreach (var place in account.Places.Where(place => place.Value < tooOld).ToList())
                {
                    account.Places.Remove(place.Key);
                }
            }
            file.Save(learned);
            saved = Now;
        }
    }

    public void SetDays(int days)
    {
        lock (file.Gate)
        {
            file.Read().Days = days;
        }
        Save(force: true);
    }

    /// <summary>for the Alerts page</summary>
    public object View()
    {
        lock (file.Gate)
        {
            var learned = file.Read();
            var accounts = learned.Accounts.Values;
            return new
            {
                days = learned.Days,
                accounts = accounts.Count,
                learned = accounts.Count(account => Now - account.First >= TimeSpan.FromDays(learned.Days)),
                since = accounts.Count == 0 ? (DateTime?) null : accounts.Min(account => account.First),
            };
        }
    }

    private static string? Odd(LearnedAccount account, string place, DateTime at, int hour, TimeSpan period)
    {
        if (at - account.First < period)
        {
            return null;
        }

        var isNew = !account.Places.TryGetValue(place, out var last) || at - last > period;

        // under 2% of their sign-ins
        var total = account.Hours.Sum();
        var isOddHour = total >= EnoughSignIns && account.Hours[hour] * 50 < total;

        return (isNew, isOddHour) switch
        {
            (true, true) => "new,hours",
            (true, false) => "new",
            (false, true) => "hours",
            _ => null,
        };
    }
}
