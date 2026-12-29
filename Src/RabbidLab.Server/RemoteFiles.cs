namespace RabbidLab.Server;

/// <summary>the end of a file on another computer, Length is the whole file</summary>
public sealed record RemoteFileEnd(byte[] Bytes, DateTime Written, long Length);

/// <summary>files on other computers, faked in the tests</summary>
public interface IRemoteFiles
{
    /// <summary>null when the file isn't there</summary>
    Task<RemoteFileEnd?> ReadEnd(string path, int most, string username, string password, CancellationToken stop);
}

/// <summary>over the computer's admin share, the login is only used for that connection</summary>
public sealed class WindowsRemoteFiles : IRemoteFiles
{
    public Task<RemoteFileEnd?> ReadEnd(string path, int most, string username, string password, CancellationToken stop) =>
        Task.Run(() => ReadAs(path, most, username, password), stop);

    private static RemoteFileEnd? ReadAs(string path, int most, string username, string password)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new ToolProblem($"Reading a file on another computer requires {Product.Title} running on Windows.");
        }

        return NetworkLogon.Run(username, password, () => Read(path, most), "Windows could not use those credentials.");
    }

    private static RemoteFileEnd? Read(string path, int most)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

            // UTF-16 is two bytes a letter, starting on an odd one turns it all to garbage
            var from = Math.Max(0, file.Length - most);
            from += from % 2;
            file.Seek(from, SeekOrigin.Begin);

            // the installer may still be writing, take what's there
            var bytes = new byte[(int) (file.Length - from)];
            var length = file.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false);
            return new RemoteFileEnd(bytes[..length], File.GetLastWriteTimeUtc(path), file.Length);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }
}
