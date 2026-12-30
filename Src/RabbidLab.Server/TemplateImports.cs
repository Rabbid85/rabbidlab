namespace RabbidLab.Server;

/// <summary>files somebody is importing. each person has one open, and it's gone after half a day</summary>
public sealed class TemplateImports(DataFolder folder, TimeProvider clock, ILogger<TemplateImports> logger)
{
    public const long MostUpload = 32L * 1024 * 1024 * 1024;
    private const long RoomToLeave = 1024L * 1024 * 1024;
    private const int BufferSize = 128 * 1024;
    private static readonly TimeSpan Kept = TimeSpan.FromHours(12);

    private readonly string path = Path.Combine(folder.Path, "Imports");
    private readonly Dictionary<string, TemplateImport> open = [];
    private readonly Lock gate = new();
    private bool isCleaned;

    /// <summary>keeps an uploaded file until it's closed. it only comes back when it can be imported, otherwise why not</summary>
    public async Task<(TemplateImport? Import, string? Problem)> Add(Stream body, long length, string by, CancellationToken stop)
    {
        CloseOld(by);
        Directory.CreateDirectory(path);
        var drive = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(path))!);
        if (drive.AvailableFreeSpace < length + RoomToLeave)
        {
            return (null, "There is not enough free disk space on this server for the file.");
        }

        var id = Ids.New();
        var file = Path.Combine(path, id + TemplateFiles.Extension);
        try
        {
            await using (var to = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None, BufferSize, FileOptions.Asynchronous))
            {
                await body.CopyToAsync(to, stop);
            }

            var (contents, problem) = await TemplateReader.Read(file, stop);
            if (contents is null)
            {
                DeleteFile(file);
                return (null, problem);
            }

            var import = new TemplateImport { Id = id, File = file, By = by, At = clock.GetUtcNow(), Contents = contents };
            lock (gate)
            {
                open[id] = import;
            }

            return (import, null);
        }
        catch
        {
            DeleteFile(file);
            throw;
        }
    }

    /// <summary>only finds your own</summary>
    public TemplateImport? Find(string id, string by)
    {
        lock (gate)
        {
            return open.TryGetValue(id, out var import) && import.By == by ? import : null;
        }
    }

    public void Close(TemplateImport import)
    {
        lock (import.Gate)
        {
            if (import.Running)
            {
                // still needs the file, the next upload closes it
                return;
            }
        }

        lock (gate)
        {
            open.Remove(import.Id);
        }

        DeleteFile(import.File);
    }

    private void CloseOld(string by)
    {
        List<TemplateImport> old;
        lock (gate)
        {
            if (!isCleaned && Directory.Exists(path))
            {
                // from before the server restarted
                foreach (var file in Directory.EnumerateFiles(path, "*" + TemplateFiles.Extension))
                {
                    DeleteFile(file);
                }
            }

            isCleaned = true;
            old = [.. open.Values.Where(import => import.By == by || import.At + Kept < clock.GetUtcNow())];
        }

        old.ForEach(Close);
    }

    private void DeleteFile(string file)
    {
        try
        {
            File.Delete(file);
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(problem, "The imported file {Path} could not be deleted", file);
        }
    }
}
