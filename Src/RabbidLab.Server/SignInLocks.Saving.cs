using System.Security.Cryptography;

namespace RabbidLab.Server;

/// <summary>signin-locks.json. A lock is saved at once, counts wait two seconds so a flood isn't a flood of writes</summary>
public sealed partial class SignInLocks
{
    private readonly string path;
    private JsonFile<LocksFile> file = null!;
    private byte[] secret = [];

    // the secret the way the file has it
    private string keptSecret = "";

    // the file's time when we read or wrote it, any other time means somebody else did
    private DateTime stamp;
    private DateTime saved;
    private bool unsaved;
    private ITimer? flush;

    /// <summary>for --unlock while the server runs. Names that are no account stay hidden, only the service has the secret</summary>
    public static int UnlockInFile(DataFolder folder, IReadOnlyCollection<string> keys)
    {
        var file = folder.Json<LocksFile>(FileName, JsonStyle.Indented);
        var all = file.Read();
        var unlocked = all.Names.RemoveAll(entry => entry.Locked is not null && keys.Contains(entry.Id));
        if (unlocked > 0)
        {
            file.Save(all);
        }

        return unlocked;
    }

    public void Dispose()
    {
        lock (gate)
        {
            StopTimer();

            // what --unlock wrote since wins over what we still had to save
            Sync();
            if (unsaved)
            {
                Write();
            }
        }
    }

    // without the secret the hashes match nothing anymore, so they go
    private void Load()
    {
        // before reading, so a write in between gets noticed next time
        stamp = File.GetLastWriteTimeUtc(path);
        file = folder.Json<LocksFile>(FileName, JsonStyle.Indented);
        var all = file.Read();
        var opened = all.Secret is null ? null : secrets.TryDecrypt(all.Secret);
        if (opened is null)
        {
            secret = RandomNumberGenerator.GetBytes(32);
            keptSecret = secrets.Encrypt(Convert.ToBase64String(secret));
            all.Names.RemoveAll(entry => IsHashed(entry.Id));
            all.Browsers.Clear();
        }
        else
        {
            secret = Convert.FromBase64String(opened);
            keptSecret = all.Secret!;
        }

        names.Clear();
        foreach (var entry in all.Names)
        {
            names[entry.Id] = entry;
        }

        browsers.Clear();
        foreach (var browser in all.Browsers)
        {
            browsers[browser.Id] = browser;
        }

        unsaved = false;
    }

    private void Sync()
    {
        if (File.GetLastWriteTimeUtc(path) != stamp)
        {
            Load();
        }
    }

    private void Save(DateTime now, bool atOnce)
    {
        if (atOnce || now - saved >= SaveEvery)
        {
            saved = now;
            Write();
            return;
        }

        unsaved = true;
        flush ??= clock.CreateTimer(_ => Flush(), null, SaveEvery, Timeout.InfiniteTimeSpan);
    }

    private void Flush()
    {
        lock (gate)
        {
            StopTimer();
            Sync();
            if (unsaved)
            {
                saved = Now;
                Write();
            }
        }
    }

    private void StopTimer()
    {
        flush?.Dispose();
        flush = null;
    }

    private void Write()
    {
        unsaved = false;
        try
        {
            file.Save(new LocksFile { Secret = keptSecret, Names = [.. names.Values], Browsers = [.. browsers.Values] });
            stamp = File.GetLastWriteTimeUtc(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // what's in memory still counts, and the next change tries again
            unsaved = true;
        }
    }
}
