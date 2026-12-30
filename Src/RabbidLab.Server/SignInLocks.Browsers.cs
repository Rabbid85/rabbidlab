using System.Buffers.Text;
using System.Security.Cryptography;

namespace RabbidLab.Server;

/// <summary>browsers that signed in before, so whoever guesses from somewhere else can't lock out the person at their own desk</summary>
public sealed partial class SignInLocks
{
    private const int LongestToken = 100;

    /// <summary>its id when a sign-in gave it that cookie in the last 180 days, key asks for one account only</summary>
    public string? Browser(string? token, string? key = null)
    {
        if (string.IsNullOrEmpty(token) || token.Length > LongestToken)
        {
            return null;
        }

        lock (gate)
        {
            Sync();
            if (browsers.GetValueOrDefault(Mark(token)) is not { } browser)
            {
                return null;
            }

            var isRecent = Now - browser.At < TimeSpan.FromDays(BrowserDays);
            return isRecent && (key is null || browser.Key == key) ? browser.Id : null;
        }
    }

    public Asker AskerFor(HttpContext context, string key) =>
        AtServer.Here(context) ? new Asker(Here: true) : new Asker(Browser(context.Request.Cookies[SignIn.Known], key));

    public bool IsAnyLocked(HttpContext context, IReadOnlyList<string> keys) =>
        keys.Any(key => Check(key, AskerFor(context, key)).State == LockState.Locked);

    /// <summary>gives what goes in the cookie, the one it has when that's still good</summary>
    public string Remember(string? token, string key)
    {
        lock (gate)
        {
            Sync();
            var now = Now;
            if (token is { Length: > 0 and <= LongestToken } && browsers.GetValueOrDefault(Mark(token)) is { } known && known.Key == key)
            {
                known.At = now;
                Save(now, atOnce: false);
                return token;
            }

            var theirs = browsers.Values.Where(browser => browser.Key == key);
            foreach (var old in theirs.OrderByDescending(browser => browser.At).Skip(MostBrowsers - 1).ToList())
            {
                browsers.Remove(old.Id);
            }

            var made = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
            var id = Mark(made);
            browsers[id] = new KnownBrowser { Id = id, Key = key, At = now };
            Save(now, atOnce: true);
            return made;
        }
    }

    /// <summary>their password changed, so every browser is a stranger again</summary>
    public void ForgetBrowsers(string key)
    {
        lock (gate)
        {
            Sync();
            var gone = browsers.Values.Where(browser => browser.Key == key).Select(browser => browser.Id).ToList();
            foreach (var id in gone)
            {
                browsers.Remove(id);
                names.Remove(PlainId(key, new Asker(id)));
            }

            if (gone.Count > 0)
            {
                Save(Now, atOnce: true);
            }
        }
    }
}
