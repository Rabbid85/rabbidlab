using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace RabbidLab.Server;

/// <summary>counts wrong passwords per name, whether it exists or not. Each one doubles the wait, and enough of them lock it</summary>
public sealed partial class SignInLocks : IDisposable
{
    public const int Most = 10;
    public const int LongestWait = 300;
    public const int BrowserDays = 180;

    // names that are no account here, somebody can make up as many as they like
    private const int MostOthers = 5000;
    private const int MostBrowsers = 10;

    // after this many it's a day between two tries
    private const int MostUnlocks = 5;
    private const string FileName = "signin-locks.json";

    /// <summary>how many wrong ones lock a name, Settings has these to pick from</summary>
    public static readonly int[] Choices = [3, 5, 10];

    private static readonly TimeSpan ForgetAfter = TimeSpan.FromHours(24);
    private static readonly TimeSpan SaveEvery = TimeSpan.FromSeconds(2);

    private readonly DataFolder folder;
    private readonly SettingsStore secrets;
    private readonly TimeProvider clock;
    private readonly Lock gate = new();
    private readonly Dictionary<string, LockEntry> names = new(StringComparer.Ordinal);
    private readonly Dictionary<string, KnownBrowser> browsers = new(StringComparer.Ordinal);

    // names with a password being checked right now
    private readonly HashSet<string> trying = new(StringComparer.Ordinal);
    private DateTime swept;

    public SignInLocks(DataFolder folder, SettingsStore secrets, TimeProvider clock)
    {
        this.folder = folder;
        this.secrets = secrets;
        this.clock = clock;
        path = Path.Combine(folder.Path, FileName);
        Load();
    }

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    /// <summary>CONTOSO\bob, bob@contoso.com and Bob are all the same name, accents don't count either</summary>
    public static string Key(string source, string name) =>
        $"{(source == SignIn.Directory ? "ad" : "local")}:{Fold(Ldap.Account(name.Trim()))}";

    /// <summary>2 seconds, then twice as long every time, up to five minutes</summary>
    public static int WaitAfter(int wrong) => (int) Math.Min(LongestWait, Math.Pow(2, Math.Clamp(wrong, 1, 9)));

    /// <summary>where a name stands, Begin is the one to ask before a password is checked</summary>
    public LockAnswer Check(string key, Asker asker = default)
    {
        lock (gate)
        {
            Sync();
            var now = Now;
            if (Find(key, asker) is not { } entry || IsForgotten(entry, now))
            {
                return default;
            }

            var seconds = SecondsLeft(entry, now);
            if (entry.Locked is not null)
            {
                return new LockAnswer(LockState.Locked, seconds);
            }

            return seconds > 0 ? new LockAnswer(LockState.Wait, seconds) : default;
        }
    }

    /// <summary>gives this try its turn, null when it has to wait. One at a time per name, ten sent at once count as ten</summary>
    public IDisposable? Begin(string key, Asker asker, out LockAnswer standing)
    {
        lock (gate)
        {
            standing = Check(key, asker);
            if (standing.Seconds > 0)
            {
                return null;
            }

            var id = Mark(PlainId(key, asker));
            if (trying.Add(id))
            {
                return new Turn(this, id);
            }

            standing = new LockAnswer(standing.State == LockState.Locked ? LockState.Locked : LockState.Wait, 1);
            return null;
        }
    }

    public LockAnswer Wrong(WrongTry attempt)
    {
        lock (gate)
        {
            Sync();
            var now = Now;
            Sweep(now);
            var entry = Count(attempt, now);
            if (entry.Locked is not null)
            {
                return WrongWhileLocked(entry, attempt.IsHeavy, now);
            }

            var isUsedUp = entry.Wrong >= Math.Clamp(attempt.Most, 1, Most);
            if (isUsedUp && attempt.Asker.Browser is { } browser)
            {
                // that browser is a stranger from now on, and so is this try
                names.Remove(entry.Id);
                browsers.Remove(browser);
                return Wrong(attempt with { Asker = default, IsHeavy = false });
            }

            if (isUsedUp && attempt.Asker == default)
            {
                entry.Locked = now;
                entry.Wait = null;
                Save(now, atOnce: true);
                return new LockAnswer(LockState.Locked, 0, Just: true);
            }

            var wait = WaitAfter(entry.Wrong);
            entry.Wait = now.AddSeconds(wait);
            Save(now, atOnce: false);
            return new LockAnswer(LockState.Wait, wait);
        }
    }

    /// <summary>they got in, so it starts from zero again. A locked name stays locked</summary>
    public void Right(string key, Asker asker = default)
    {
        lock (gate)
        {
            Sync();
            if (Find(key, asker) is { Locked: null } entry)
            {
                names.Remove(entry.Id);
                Save(Now, atOnce: false);
            }
        }
    }

    /// <summary>false when it wasn't locked</summary>
    public bool Unlock(string key)
    {
        lock (gate)
        {
            Sync();
            if (Find(key, default) is not { Locked: not null } entry)
            {
                return false;
            }

            names.Remove(entry.Id);
            Save(Now, atOnce: true);
            return true;
        }
    }

    /// <summary>the latest first. Others is how many locked names are no account here</summary>
    public (IReadOnlyList<LockedAccount> Accounts, int Others) Locked()
    {
        lock (gate)
        {
            Sync();
            var now = Now;
            var locked = names.Values.Where(entry => entry.Locked is not null && !IsForgotten(entry, now)).ToList();
            var accounts = locked
                .Where(entry => !IsHashed(entry.Id))
                .OrderByDescending(entry => entry.Locked)
                .Select(entry => new LockedAccount(entry.Id, entry.Name, entry.Wrong, entry.Locked, entry.From))
                .ToList();
            return (accounts, locked.Count - accounts.Count);
        }
    }

    // the way AD compares names: no case, no accents, and wide letters are the plain ones
    private static string Fold(string name)
    {
        try
        {
            var letters = name.Normalize(NormalizationForm.FormKD)
                .Where(letter => CharUnicodeInfo.GetUnicodeCategory(letter) != UnicodeCategory.NonSpacingMark);
            return string.Concat(letters).ToLowerInvariant();
        }
        catch (ArgumentException)
        {
            // half an emoji, it can't be normalized
            return name.ToLowerInvariant();
        }
    }

    private static bool IsHashed(string id) => id.StartsWith('#');

    // a day after the last wrong one. An account stays locked until somebody unlocks it
    private static bool IsForgotten(LockEntry entry, DateTime now) =>
        entry.Locked is null ? now - entry.Last > ForgetAfter : IsHashed(entry.Id) && now - entry.Locked > ForgetAfter;

    // never longer than a wait can be, the clock may have been wrong when it was set
    private static int SecondsLeft(LockEntry entry, DateTime now)
    {
        if (entry.Wait is not { } wait || wait <= now)
        {
            return 0;
        }

        var longest = entry.Locked is null ? LongestWait : ForgetAfter.TotalSeconds;
        return (int) Math.Min(Math.Ceiling((wait - now).TotalSeconds), longest);
    }

    private static string PlainId(string key, Asker asker)
    {
        if (asker.Here)
        {
            return $"here|{key}";
        }

        return asker.Browser is { } browser ? $"b:{browser}|{key}" : key;
    }

    private string HashedId(string key, Asker asker) => $"#{Mark(PlainId(key, asker))}";

    private string Mark(string text) => Convert.ToBase64String(HMACSHA256.HashData(secret, Encoding.UTF8.GetBytes(text)));

    private LockEntry? Find(string key, Asker asker) =>
        names.GetValueOrDefault(PlainId(key, asker)) ?? names.GetValueOrDefault(HashedId(key, asker));

    private LockEntry Count(WrongTry attempt, DateTime now)
    {
        var entry = Find(attempt.Key, attempt.Asker);
        if (entry is not null && IsForgotten(entry, now))
        {
            names.Remove(entry.Id);
            entry = null;
        }

        if (entry is null)
        {
            entry = Add(attempt);
        }
        else if (attempt.IsKnown && IsHashed(entry.Id))
        {
            // it turned out to be an account, so it's kept by name from now on
            names.Remove(entry.Id);
            entry.Id = PlainId(attempt.Key, attempt.Asker);
            names[entry.Id] = entry;
        }

        entry.Wrong = Math.Min(entry.Wrong + 1, 1_000_000);
        entry.Last = now;
        entry.From = attempt.From;
        entry.Name = IsHashed(entry.Id) ? "" : attempt.Key[(attempt.Key.IndexOf(':') + 1)..];
        return entry;
    }

    private LockEntry Add(WrongTry attempt)
    {
        if (!attempt.IsKnown)
        {
            MakeRoom();
        }

        var id = attempt.IsKnown ? PlainId(attempt.Key, attempt.Asker) : HashedId(attempt.Key, attempt.Asker);
        var entry = new LockEntry { Id = id };
        names[id] = entry;
        return entry;
    }

    private LockAnswer WrongWhileLocked(LockEntry entry, bool isHeavy, DateTime now)
    {
        if (isHeavy)
        {
            entry.Unlocks++;
        }

        var wait = entry.Unlocks >= MostUnlocks ? (int) ForgetAfter.TotalSeconds : LongestWait;
        entry.Wait = now.AddSeconds(wait);
        Save(now, atOnce: isHeavy);
        return new LockAnswer(LockState.Locked, wait);
    }

    private void Sweep(DateTime now)
    {
        if (now - swept < TimeSpan.FromMinutes(1))
        {
            return;
        }

        swept = now;
        foreach (var (id, entry) in names)
        {
            if (IsForgotten(entry, now))
            {
                names.Remove(id);
                unsaved = true;
            }
        }

        foreach (var (id, browser) in browsers)
        {
            if (now - browser.At >= TimeSpan.FromDays(BrowserDays))
            {
                browsers.Remove(id);
                unsaved = true;
            }
        }
    }

    // the oldest hundred go, locked ones last
    private void MakeRoom()
    {
        var others = names.Values.Where(entry => IsHashed(entry.Id)).ToList();
        if (others.Count < MostOthers)
        {
            return;
        }

        foreach (var old in others.OrderBy(entry => entry.Locked is not null).ThenBy(entry => entry.Last).Take(100))
        {
            names.Remove(old.Id);
        }
    }

    /// <summary>a name's turn, given back when the password was checked</summary>
    private sealed class Turn(SignInLocks owner, string id) : IDisposable
    {
        public void Dispose()
        {
            lock (owner.gate)
            {
                owner.trying.Remove(id);
            }
        }
    }
}
