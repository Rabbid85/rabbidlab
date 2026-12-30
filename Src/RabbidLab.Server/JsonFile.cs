using System.Text.Json;

namespace RabbidLab.Server;

/// <summary>one JSON file in the data folder, read once and saved with a backup copy next to it</summary>
public sealed class JsonFile<T>(string path, JsonSerializerOptions options, ILogger? log = null, bool watch = false) where T : class, new()
{
    private const long CheckEvery = 1000;

    private T? value;

    // the file's write time when it was read or saved
    private DateTime written;
    private long checkedAt;

    // only a file that was fine replaces the backup copy
    private bool isGood;

    private string Backup => path + ".bak";

    public Lock Gate { get; } = new();

    public bool Exists => File.Exists(path) || File.Exists(Backup);

    /// <summary>the file is there, but it and its backup copy can't be read, so Read gave an empty one</summary>
    public bool Broken { get; private set; }

    /// <summary>with watch, a file something else wrote is read again, checked once a second at most</summary>
    public T Read()
    {
        lock (Gate)
        {
            if (value is not null && (!watch || Environment.TickCount64 - checkedAt < CheckEvery))
            {
                return value;
            }

            checkedAt = Environment.TickCount64;
            var writtenNow = File.GetLastWriteTimeUtc(path);
            if (value is null || writtenNow != written)
            {
                value = Load();
                written = writtenNow;
            }

            return value;
        }
    }

    public void Save(T next)
    {
        lock (Gate)
        {
            var temp = path + ".tmp";
            using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, next, options);
                stream.Flush(flushToDisk: true);
            }

            if (Broken && File.Exists(path))
            {
                // someone may still want to mend it
                File.Copy(path, path + ".broken", overwrite: true);
            }

            PutInPlace(temp);
            value = next;
            isGood = true;
            Broken = false;
            written = File.GetLastWriteTimeUtc(path);
        }
    }

    /// <summary>the backup copy goes too, or it would come right back</summary>
    public void Delete()
    {
        lock (Gate)
        {
            File.Delete(path);
            File.Delete(Backup);
            value = new T();
            isGood = false;
            Broken = false;
        }
    }

    private void PutInPlace(string temp)
    {
        if (!isGood || !File.Exists(path))
        {
            File.Move(temp, path, overwrite: true);
            return;
        }

        try
        {
            File.Replace(temp, path, Backup, ignoreMetadataErrors: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // no backup this time
            File.Move(temp, path, overwrite: true);
        }
    }

    private T Load()
    {
        var name = Path.GetFileName(path);
        var (saved, problem) = Load(path);
        isGood = saved is not null;
        Broken = false;
        if (saved is not null)
        {
            return saved;
        }

        var why = problem ?? "is missing";
        var (kept, backupProblem) = Load(Backup);
        if (kept is not null)
        {
            log?.LogWarning("{File} {Why}, so its backup copy ({Backup}) is used", name, why, name + ".bak");
            return kept;
        }

        Broken = (problem ?? backupProblem) is not null;
        if (Broken)
        {
            log?.LogError("{File} {Why} and has no usable backup copy, so nothing was read from it", name, why);
        }

        return new T();
    }

    // neither when the file isn't there
    private (T? Saved, string? Problem) Load(string file)
    {
        if (!File.Exists(file))
        {
            return (null, null);
        }

        var text = File.ReadAllText(file);
        if (string.IsNullOrWhiteSpace(text))
        {
            return (null, "is empty");
        }

        try
        {
            var saved = JsonSerializer.Deserialize<T>(text, options);
            return (saved, saved is null ? "is empty" : null);
        }
        catch (JsonException)
        {
            return (null, "can't be read");
        }
    }
}
