using System.Text.RegularExpressions;

namespace RabbidLab.Updater;

/// <summary>the Updates folder: installers, Setup's logs, and the version that was tried last</summary>
internal sealed partial class UpdateFolder(string path)
{
    private sealed record UpdateFile(string Path, string Version, string Kind);

    private readonly string lastTry = Path.Combine(path, "last-try.txt");
    private string? triedVersion;
    private DateTime triedAt;

    public string Location => path;

    public string Installer(string version) => Path.Combine(path, $"RabbidLab-Setup-{version}.exe");

    public string Log(string version) => Path.Combine(path, $"update-{version}.log");

    public void RememberTry(string version)
    {
        triedVersion = version;
        triedAt = DateTime.UtcNow;
        try
        {
            Directory.CreateDirectory(path);
            File.WriteAllText(lastTry, version);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // disk full, it's still remembered until the console restarts
        }
    }

    public bool WasTried(string version, TimeSpan within)
    {
        if (version == triedVersion && DateTime.UtcNow - triedAt < within)
        {
            return true;
        }

        return ReadLastTry() == version && DateTime.UtcNow - File.GetLastWriteTimeUtc(lastTry) < within;
    }

    /// <summary>into the same log as Setup's, for when Setup never ran</summary>
    public void WriteFailure(string version, string why)
    {
        try
        {
            File.AppendAllText(Log(version), $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  FAILED: {why}{Environment.NewLine}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // the service log has it too
        }
    }

    /// <summary>the last failure in the log as a sentence, or null</summary>
    public string? ReadFailure(string version)
    {
        try
        {
            const string Mark = "FAILED: ";
            var line = File.ReadLines(Log(version)).LastOrDefault(line => line.Contains(Mark, StringComparison.Ordinal));
            if (line is null)
            {
                return null;
            }

            // Setup writes the exception with its type, and the one that caused it after an arrow
            var problem = line[(line.IndexOf(Mark, StringComparison.Ordinal) + Mark.Length)..].Split(" ---> ")[0];
            var why = ExceptionType().Replace(problem, "").Trim().TrimEnd('.');
            return why.Length == 0 ? null : why + ".";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>keeps the installers and logs of this version, the newest and the last one tried</summary>
    public void Tidy(string current)
    {
        try
        {
            if (!Directory.Exists(path))
            {
                return;
            }

            var files = Directory.GetFiles(path).Select(Parse).OfType<UpdateFile>().ToList();
            var newest = files
                .Where(file => file.Kind != ".exe.part" && Version.TryParse(file.Version, out _))
                .MaxBy(file => Version.Parse(file.Version));
            string?[] kept = [current, ReadLastTry(), newest?.Version];
            foreach (var file in files)
            {
                if (file.Kind == ".exe.part" || !kept.Contains(file.Version, StringComparer.OrdinalIgnoreCase))
                {
                    File.Delete(file.Path);
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // next start
        }
    }

    /// <summary>the version this one replaced, on its first run; earlier when nothing wrote it down</summary>
    public static string? ReadReplaced(string dataFolder, string current)
    {
        var file = Path.Combine(dataFolder, "version.txt");
        string? before = null;
        try
        {
            before = File.Exists(file) ? File.ReadAllText(file).Trim() : null;
            if (before is null && new UpdateFolder(Path.Combine(dataFolder, "Updates")).ReadLastTry() == current)
            {
                before = "earlier";
            }

            File.WriteAllText(file, current);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // then nobody hears that it was updated
        }

        return before == current ? null : before;
    }

    private string? ReadLastTry() => File.Exists(lastTry) ? File.ReadAllText(lastTry).Trim() : null;

    private static UpdateFile? Parse(string file)
    {
        var match = UpdateFileName().Match(Path.GetFileName(file));
        return match.Success ? new UpdateFile(file, match.Groups[1].Value, match.Groups[2].Value) : null;
    }

    [GeneratedRegex(@"^(?:RabbidLab-Setup-|update-)(.+?)(\.exe\.part|\.exe|\.log)$")]
    private static partial Regex UpdateFileName();

    [GeneratedRegex(@"^[\w.]+Exception: ")]
    private static partial Regex ExceptionType();
}
