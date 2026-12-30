using System.Security.Cryptography;
using System.Text;

namespace RabbidLab.Server;

public enum MfaAnswer
{
    Right,
    Wrong,

    /// <summary>too many wrong ones, this one wasn't even looked at</summary>
    Wait,
}

/// <summary>authenticator apps, everybody has one. Five wrong codes in ten minutes and they have to wait</summary>
public sealed class Mfa(DataFolder folder, SettingsStore secrets, TimeProvider clock)
{
    /// <summary>how long the code from a reset works</summary>
    public static readonly TimeSpan ResetLife = TimeSpan.FromHours(24);

    private static readonly TimeSpan DraftLife = TimeSpan.FromMinutes(10);

    private readonly JsonFile<MfaFile> file = folder.Json<MfaFile>("mfa.json", JsonStyle.Indented);
    private readonly Limiter limiter = new(5, clock);

    // being set up in Settings, until the first code shows their app has it too
    private readonly Dictionary<string, Draft> drafts = [];

    private Lock Gate => file.Gate;

    /// <summary>null when they have none</summary>
    public DateTime? Since(string source, string username)
    {
        lock (Gate)
        {
            return file.Read().People.FirstOrDefault(entry => entry.Is(source, username))?.Since;
        }
    }

    public bool Has(Who who) => Since(who.Source, who.Username) is not null;

    /// <summary>every code works once, and never one from before it</summary>
    public MfaAnswer Check(Who who, string? code) =>
        Limited(who, () =>
        {
            lock (Gate)
            {
                var all = file.Read();
                var entry = all.People.FirstOrDefault(entry => entry.Is(who));
                if (entry is null || secrets.TryDecrypt(entry.Secret) is not { } secret)
                {
                    return false;
                }

                if (Totp.Match(secret, code, clock.GetUtcNow()) is not { } step || step <= entry.Used)
                {
                    return false;
                }

                entry.Used = step;
                file.Save(all);
                return true;
            }
        });

    /// <summary>a new secret from Settings, Confirm has ten minutes to come with a code for it</summary>
    public string Begin(Who who)
    {
        var secret = Totp.NewSecret();
        var now = clock.GetUtcNow();
        lock (Gate)
        {
            foreach (var (key, draft) in drafts)
            {
                if (draft.Until < now)
                {
                    drafts.Remove(key);
                }
            }

            drafts[KeyOf(who)] = new Draft(secrets.Encrypt(secret), now + DraftLife);
        }

        return secret;
    }

    /// <summary>null when nothing is being set up</summary>
    public MfaAnswer? Confirm(Who who, string? code)
    {
        if (OpenDraft(who) is not { } secret)
        {
            return null;
        }

        var answer = Enable(who, secret, code);
        if (answer == MfaAnswer.Right)
        {
            lock (Gate)
            {
                drafts.Remove(KeyOf(who));
            }
        }

        return answer;
    }

    /// <summary>replaces the app they had, and uses up a reset</summary>
    public MfaAnswer Enable(Who who, string secret, string? code) =>
        Limited(who, () =>
        {
            var now = clock.GetUtcNow();
            if (Totp.Match(secret, code, now) is not { } step)
            {
                return false;
            }

            lock (Gate)
            {
                var all = file.Read();
                RemoveFrom(all, who.Source, who.Username);
                all.People.Add(new MfaEntry
                {
                    Source = who.Source,
                    Username = who.Username,
                    Secret = secrets.Encrypt(secret),
                    Since = now.UtcDateTime,
                    Used = step,
                });
                file.Save(all);
            }

            return true;
        });

    /// <summary>an old reset goes with it</summary>
    public void Remove(string source, string username)
    {
        lock (Gate)
        {
            var all = file.Read();
            if (RemoveFrom(all, source, username))
            {
                file.Save(all);
            }
        }
    }

    /// <summary>for a lost phone, gives the code that setting up the next app takes. We only keep its hash</summary>
    public string Reset(string source, string username)
    {
        var code = TypedCode.New();
        lock (Gate)
        {
            var all = file.Read();
            RemoveFrom(all, source, username);
            all.Resets.Add(new MfaReset
            {
                Source = source,
                Username = username,
                Hash = HashOf(code),
                Until = (clock.GetUtcNow() + ResetLife).UtcDateTime,
            });
            file.Save(all);
        }

        return code;
    }

    /// <summary>reset, and no new app yet</summary>
    public bool ResetWaiting(string source, string username)
    {
        lock (Gate)
        {
            return file.Read().Resets.Any(reset => reset.Is(source, username));
        }
    }

    public bool ResetWaiting(Who who) => ResetWaiting(who.Source, who.Username);

    /// <summary>their code ran out before they used it, somebody has to reset them again</summary>
    public bool ResetExpired(string source, string username)
    {
        lock (Gate)
        {
            var theirs = file.Read().Resets.Where(reset => reset.Is(source, username)).ToList();
            return theirs.Count > 0 && theirs.All(reset => reset.Until <= clock.GetUtcNow().UtcDateTime);
        }
    }

    public bool ResetExpired(Who who) => ResetExpired(who.Source, who.Username);

    /// <summary>the code from a reset, it shares the five tries with the ones from the app</summary>
    public MfaAnswer CheckReset(Who who, string? code) =>
        Limited(who, () =>
        {
            var typed = HashOf((code ?? "").Trim().ToUpperInvariant().Replace(" ", ""));
            var now = clock.GetUtcNow().UtcDateTime;
            lock (Gate)
            {
                var reset = file.Read().Resets.FirstOrDefault(reset => reset.Is(who) && reset.Until > now);
                return reset is not null && SecretText.Same(reset.Hash, typed);
            }
        });

    /// <summary>local, Windows or the domain's, everybody with that name who has an app or a reset</summary>
    public List<(string Source, string Username)> WithName(string username)
    {
        lock (Gate)
        {
            var all = file.Read();
            var people = all.People.Select(entry => (entry.Source, entry.Username));
            var resets = all.Resets.Select(reset => (reset.Source, reset.Username));
            return people.Concat(resets)
                .Where(person => string.Equals(person.Username, username, StringComparison.OrdinalIgnoreCase))
                .DistinctBy(person => person.Source)
                .ToList();
        }
    }

    private static bool RemoveFrom(MfaFile all, string source, string username)
    {
        var entries = all.People.RemoveAll(entry => entry.Is(source, username));
        var resets = all.Resets.RemoveAll(reset => reset.Is(source, username));
        return entries + resets > 0;
    }

    // with or without the dashes
    private static string HashOf(string code) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(code.Replace("-", ""))));

    private static string KeyOf(Who who) => $"{who.Source}:{who.Username.ToLowerInvariant()}";

    // taken before it's checked, so sending a hundred at once is still five
    private MfaAnswer Limited(Who who, Func<bool> isRight)
    {
        var key = KeyOf(who);
        if (!limiter.Take(key))
        {
            return MfaAnswer.Wait;
        }

        if (!isRight())
        {
            return MfaAnswer.Wrong;
        }

        limiter.GiveBack(key);
        return MfaAnswer.Right;
    }

    private string? OpenDraft(Who who)
    {
        lock (Gate)
        {
            return drafts.TryGetValue(KeyOf(who), out var draft) && draft.Until >= clock.GetUtcNow()
                ? secrets.TryDecrypt(draft.Secret)
                : null;
        }
    }

    /// <summary>Secret is encrypted, like the ones in the file</summary>
    private sealed record Draft(string Secret, DateTimeOffset Until);
}
