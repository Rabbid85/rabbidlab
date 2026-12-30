using System.Security.Principal;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;

namespace RabbidLab.Server;

/// <summary>where everything is saved: DataPath in the config, RABBIDLAB_DATA, or the usual place for the system</summary>
public sealed class DataFolder
{
    private const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    private DataFolder(string path, ILogger log)
    {
        Path = path;
        Log = log;
    }

    public string Path { get; }

    /// <summary>where the files kept here say what went wrong with them</summary>
    public ILogger Log { get; }

    public JsonFile<T> Json<T>(string name, JsonSerializerOptions options, bool watch = false) where T : class, new() =>
        new(System.IO.Path.Combine(Path, name), options, Log, watch);

    public static DataFolder Resolve(IConfiguration config, ILogger? log = null)
    {
        log ??= NullLogger.Instance;
        var path = config["DataPath"];
        if (string.IsNullOrWhiteSpace(path))
        {
            path = Environment.GetEnvironmentVariable("RABBIDLAB_DATA");
        }

        if (string.IsNullOrWhiteSpace(path))
        {
            path = UsualPath();
        }

        if (Directory.Exists(path))
        {
            Secure(path, log);
        }
        else
        {
            CreateLocked(path);
        }

        return new DataFolder(path, log);
    }

    /// <summary>a folder only administrators, SYSTEM and the account we run as can open</summary>
    public static void CreateLocked(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            FolderLock.Create(path);
            return;
        }

        Directory.CreateDirectory(path, OwnerOnly);
    }

    private static string UsualPath()
    {
        if (Product.InContainer)
        {
            return "/data";
        }

        if (!OperatingSystem.IsWindows())
        {
            return "/var/lib/rabbidlab";
        }

        var programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        return System.IO.Path.Combine(programData, Product.Name);
    }

    private static void Secure(string path, ILogger log)
    {
        try
        {
            // what a link points at isn't ours to lock
            if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
            {
                log.LogWarning(
                    "The data folder {Path} is a link to another folder, so its permissions were left as they are. Check that only administrators can open it",
                    path);
                return;
            }

            if (OperatingSystem.IsWindows())
            {
                if (!FolderLock.IsLocked(path))
                {
                    FolderLock.Lock(path);
                    log.LogWarning(
                        "The data folder {Path} was open to other accounts. Its permissions were reset: only administrators, SYSTEM and the account {Product} runs as can open it",
                        path,
                        Product.Name);
                }

                return;
            }

            if ((File.GetUnixFileMode(path) & ~OwnerOnly) != 0)
            {
                File.SetUnixFileMode(path, OwnerOnly);
            }
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException or InvalidOperationException or IdentityNotMappedException)
        {
            log.LogWarning(e, "The permissions of the data folder {Path} could not be checked or reset", path);
        }
    }
}
