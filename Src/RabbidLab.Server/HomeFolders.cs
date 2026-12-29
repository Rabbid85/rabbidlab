using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;

namespace RabbidLab.Server;

/// <summary>the service account's own sign-in, for shares and print servers</summary>
public interface IServiceLogin
{
    /// <summary>null until the service account is set up</summary>
    (string Username, string Password)? Login();
}

public sealed partial class DirectoryTools : IServiceLogin
{
    public (string Username, string Password)? Login()
    {
        if (Load() is not { Account: { } account, Domain: { } domain, Scope: not null } saved)
        {
            return null;
        }
        return secrets.TryDecrypt(saved.Password) is { } password ? ($"{domain}\\{account}", password) : null;
    }
}

/// <summary>home folders as the service account, so the share decides what it may do</summary>
public sealed class HomeFolders(IServiceLogin service) : IHomeFolders
{
    public Task<string> Create(string path, string sid, CancellationToken stop) => AsService(path, "create", () =>
    {
        var folder = Directory.CreateDirectory(path);
        var access = folder.GetAccessControl();
        access.AddAccessRule(new FileSystemAccessRule(
            new SecurityIdentifier(sid),
            FileSystemRights.FullControl,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
            PropagationFlags.None,
            AccessControlType.Allow));
        folder.SetAccessControl(access);
        return folder.FullName;
    });

    public Task<string> Move(string path, string intoFolder, CancellationToken stop)
    {
        Check(intoFolder, isShareFine: true);
        return AsService(path, "move", () =>
        {
            if (!Directory.Exists(path))
            {
                throw new ToolProblem($"The folder {path} does not exist.");
            }

            Directory.CreateDirectory(intoFolder);
            var target = FreeName(intoFolder, Path.GetFileName(path.TrimEnd('\\')));

            // a rename only works inside one share
            if (string.Equals(ShareOf(path), ShareOf(target), StringComparison.OrdinalIgnoreCase))
            {
                Directory.Move(path, target);
            }
            else
            {
                Copy(new DirectoryInfo(path), target, stop);
                Directory.Delete(path, true);
            }
            return target;
        });
    }

    public Task Delete(string path, CancellationToken stop) => AsService(path, "delete", () =>
    {
        if (Directory.Exists(path))
        {
            Directory.Delete(path, true);
        }
        return true;
    });

    private static string FreeName(string folder, string name)
    {
        var path = Path.Combine(folder, name);
        for (var number = 2; Path.Exists(path); number++)
        {
            path = Path.Combine(folder, $"{name} ({number})");
        }
        return path;
    }

    private static void Copy(DirectoryInfo from, string to, CancellationToken stop)
    {
        var copy = Directory.CreateDirectory(to);
        copy.SetAccessControl(from.GetAccessControl());
        foreach (var file in from.EnumerateFiles())
        {
            stop.ThrowIfCancellationRequested();
            file.CopyTo(Path.Combine(to, file.Name));
        }

        foreach (var folder in from.EnumerateDirectories())
        {
            Copy(folder, Path.Combine(to, folder.Name), stop);
        }
    }

    private static string ShareOf(string path) => string.Join('\\', path.TrimStart('\\').Split('\\').Take(2));

    // never the share itself, unless something goes into it
    internal static void Check(string path, bool isShareFine = false)
    {
        var parts = PersonSteps.IsShare(path) ? path.Trim('\\').Split('\\') : [];
        var isBad = parts.Length < (isShareFine ? 2 : 3) || parts.Any(part => part is "" or "." or "..");
        if (!isBad)
        {
            return;
        }

        throw new ToolProblem(isShareFine
            ? $@"{path} is not a share. Enter a path such as \\FS01\Archive$."
            : $@"{path} is not a folder on a share, such as \\FS01\Home$\gsutton.");
    }

    private Task<T> AsService<T>(string path, string doing, Func<T> work)
    {
        Check(path);
        if (!OperatingSystem.IsWindows())
        {
            throw new ToolProblem($"Home folders can only be changed when {Product.Title} runs on Windows.");
        }

        var (username, password) = service.Login()
            ?? throw new ToolProblem(
                "The Active Directory service account is not configured. Configure it first.",
                StatusCodes.Status409Conflict);
        return Task.Run(() => SignedInAs(username, password, path, doing, work));
    }

    [SupportedOSPlatform("windows")]
    private static T SignedInAs<T>(string username, string password, string path, string doing, Func<T> work)
    {
        try
        {
            return NetworkLogon.Run(username, password, work, $"Windows could not sign in as {username} to reach {path}.");
        }
        catch (UnauthorizedAccessException)
        {
            throw new ToolProblem(
                $"Access denied. {username} does not have permission to {doing} {path}. Give it Modify on the share and its folders.");
        }
        catch (Exception e) when (e is IOException or ArgumentException)
        {
            throw new ToolProblem($"Could not {doing} {path}: {e.Message}");
        }
    }
}
