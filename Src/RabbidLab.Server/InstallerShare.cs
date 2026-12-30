using System.Text.RegularExpressions;

namespace RabbidLab.Server;

/// <summary>installers on a file share, the server reads them as its own account</summary>
public partial class InstallerShare
{
    private const int LongestFolder = 180;
    private const int BufferSize = 128 * 1024;

    /// <summary>how big a file is, or why it can't be read</summary>
    public (long Size, string? Problem) Look(string path)
    {
        if (Administrative().IsMatch(path))
        {
            return (0, $"{path} is on an administrative share. Move the installer to a file share.");
        }

        try
        {
            // opening it is the only way to know, a share also lists files we may not read
            using var file = Open(path);
            return (file.Length, null);
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
        {
            var account = $"{Environment.UserDomainName}\\{Environment.MachineName}$";
            return (0, $"The server could not read {path}. It reads it as {account}.");
        }
    }

    /// <summary>why installers can't go in this folder, or null</summary>
    public string? FolderProblem(string path)
    {
        var parts = path.TrimEnd('\\').Split('\\');
        var isShare = path.StartsWith(@"\\", StringComparison.Ordinal) && parts.Length >= 4 && parts.Skip(2).All(Folders.IsName);
        if (!isShare || path.Length > LongestFolder)
        {
            return @"Enter the share for the installers as a path, such as \\FS01\Software.";
        }

        return Administrative().IsMatch(path)
            ? "Installers cannot go on an administrative share. Enter a file share."
            : null;
    }

    public virtual bool Has(string path) => File.Exists(path);

    public virtual Stream Open(string path) => new FileStream(
        path,
        FileMode.Open,
        FileAccess.Read,
        FileShare.Read | FileShare.Delete,
        BufferSize,
        FileOptions.Asynchronous | FileOptions.SequentialScan);

    /// <summary>writes a new file. it only gets its name once all of it is there</summary>
    public virtual async Task Put(string path, Func<Stream, Task> write)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var part = path + ".part";
        try
        {
            await using (var to = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, BufferSize, FileOptions.Asynchronous))
            {
                await write(to);
            }

            File.Move(part, path);
        }
        catch
        {
            File.Delete(part);
            throw;
        }
    }

    // C$, ADMIN$ and IPC$. a package that names one of those could export this server's own files
    [GeneratedRegex(@"^\\\\[^\\]+\\([A-Za-z]|ADMIN|IPC)\$(\\|$)", RegexOptions.IgnoreCase)]
    private static partial Regex Administrative();
}
