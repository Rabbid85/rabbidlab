using System.Runtime.Versioning;

namespace RabbidLab.Server;

/// <summary>files in SYSVOL, as whatever admin was typed</summary>
public interface ISysvol
{
    Task<byte[]> Read(string path, string username, string password, CancellationToken stop);

    Task Write(string path, byte[] data, string username, string password, CancellationToken stop);
}

public sealed class WindowsSysvol : ISysvol
{
    public Task<byte[]> Read(string path, string username, string password, CancellationToken stop) =>
        RunAs(username, password, () => File.ReadAllBytes(path));

    public Task Write(string path, byte[] data, string username, string password, CancellationToken stop) =>
        RunAs(username, password, () =>
        {
            // a new GPO doesn't have its folders yet
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, data);
            return true;
        });

    private static Task<T> RunAs<T>(string username, string password, Func<T> work) =>
        Task.Run(() => OperatingSystem.IsWindows()
            ? RunOnWindows(username, password, work)
            : throw new ToolProblem($"Writing Group Policy files requires {Product.Title} running on Windows with access to SYSVOL."));

    [SupportedOSPlatform("windows")]
    private static T RunOnWindows<T>(string username, string password, Func<T> work)
    {
        try
        {
            return NetworkLogon.Run(username, password, work, "Windows could not use those credentials to access SYSVOL.");
        }
        catch (UnauthorizedAccessException)
        {
            throw new ToolProblem($"Access denied. {Ldap.Account(username)} does not have permission to change this GPO's files in SYSVOL. This requires a Domain Admin, or permissions delegated in Group Policy Management.");
        }
        catch (IOException e)
        {
            throw new ToolProblem($"Could not reach SYSVOL: {e.Message}");
        }
    }
}
