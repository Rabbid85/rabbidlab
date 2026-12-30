using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace RabbidLab.Server;

/// <summary>captures: from Sysprep on the reference computer to the last piece of its image</summary>
public sealed partial class Images
{
    public const string Preparing = "preparing";
    public const string Capturing = "capturing";
    public const string Uploading = "uploading";
    public const string Failed = "failed";

    /// <summary>the most one piece may be, and what the imaging tool sends</summary>
    public const int Piece = 8 * 1024 * 1024;

    public const int MaxProblem = 500;

    // from Capture to the last piece
    private static readonly TimeSpan Life = TimeSpan.FromHours(24);

    // Sysprep says nothing while it runs, windows pe talks all the time
    private static readonly TimeSpan QuietWhilePreparing = TimeSpan.FromHours(3);
    private static readonly TimeSpan QuietInWindowsPe = TimeSpan.FromMinutes(30);

    private readonly ConcurrentDictionary<string, bool> writing = [];

    public IReadOnlyList<ImageCapture> Captures()
    {
        lock (file.Gate)
        {
            return [.. file.Read().Captures.OrderByDescending(c => c.Started)];
        }
    }

    /// <summary>start one from this computer, the token goes to the computer and is never saved</summary>
    public (ImageCapture? Capture, string? Token, string? Problem) Begin(
        string name,
        Client computer,
        IEnumerable<string> software,
        string by)
    {
        lock (file.Gate)
        {
            var saved = file.Read();
            EndLost(saved, c => c.Client == computer.Id || SameName(c.Name, name));
            if (BadName(saved, name) is { } problem)
            {
                return (null, null, problem);
            }
            if (saved.Captures.Any(c => c.Client == computer.Id && IsOpen(c)))
            {
                return (null, null, $"An image of {computer.Computer} is already being captured.");
            }

            var id = Ids.New();
            var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            var capture = new ImageCapture
            {
                Id = id,
                Name = name,
                Client = computer.Id,
                Computer = computer.Computer,
                Os = computer.Os,
                Software = [.. software],
                By = by,
                Started = Now,
                Heard = Now,
                TokenHash = HashOf(token),
                File = Path.Combine(FolderIn(saved), FileNameFor(name, id)),
            };
            saved.Captures.RemoveAll(c => c.Client == computer.Id && c.State == Failed);
            saved.Captures.Add(capture);
            file.Save(saved);
            return (capture, token, null);
        }
    }

    private static string FileNameFor(string name, string id)
    {
        var plain = NotPlain().Replace(name, "-").Trim('-');
        return $"{(plain.Length == 0 ? "Image" : plain)}-{id}.wim";
    }

    private bool IsOpen(ImageCapture capture) => capture.State != Failed && Now - capture.Started < Life;

    /// <summary>how it's going and what went wrong. Until windows pe talks to us only the job knows</summary>
    public (string State, string? Problem) StateOf(ImageCapture capture)
    {
        if (capture.State == Failed)
        {
            return (Failed, capture.Problem);
        }

        var isPreparing = capture.State == Preparing;
        if (isPreparing && WhyJobFailed(capture.Job) is { } problem)
        {
            return (Failed, problem);
        }

        var quiet = isPreparing ? QuietWhilePreparing : QuietInWindowsPe;
        return Now - capture.Heard > quiet
            ? (Failed, "The computer stopped responding.")
            : (capture.State, null);
    }

    private string? WhyJobFailed(string? jobId)
    {
        var target = jobs.Read(all => all.FirstOrDefault(job => job.Id == jobId)?.Targets.FirstOrDefault() is { } found
            ? (found.State, found.Problem, found.Client)
            : default);
        if (target.State is null)
        {
            return null;
        }
        if (!DeviceJobs.HasFailed(target.State) && target.State is not (DeviceJobs.Cancelled or DeviceJobs.Expired))
        {
            return null;
        }

        // the last line is the one that says why
        var output = jobs.Output(jobId!, target.Client)?.FirstOrDefault()?.Trim();
        var lastLine = output?.Split('\n')[^1].Trim();
        return string.IsNullOrEmpty(lastLine) ? target.Problem ?? "Sysprep could not be run on the computer." : lastLine;
    }

    // one the list already shows as failed doesn't hold up the next try
    private void EndLost(ImagesFile saved, Predicate<ImageCapture> isInTheWay)
    {
        foreach (var capture in saved.Captures.Where(c => c.State != Failed && isInTheWay(c)))
        {
            var (state, problem) = StateOf(capture);
            if (state == Failed)
            {
                End(capture, problem!);
            }
        }
    }

    public void SetJob(string id, string job) => Change(id, capture => capture.Job = job);

    /// <summary>the capture this token is for, null once it ended</summary>
    public ImageCapture? ByToken(string? token)
    {
        if (token is not { Length: 64 })
        {
            return null;
        }

        var hash = HashOf(token);
        lock (file.Gate)
        {
            return file.Read().Captures.FirstOrDefault(c => IsOpen(c) && SecretText.Same(c.TokenHash, hash));
        }
    }

    /// <summary>what the reference computer is doing now</summary>
    public void Say(string id, string state, int percent) => Change(id, capture =>
    {
        capture.State = state == Uploading ? Uploading : Capturing;
        capture.Percent = Math.Clamp(percent, 0, 100);
        capture.Heard = Now;
    });

    public void Fail(string id, string why) => Change(id, capture => End(capture, why));

    private void End(ImageCapture capture, string why)
    {
        capture.State = Failed;
        capture.Problem = why.Length > MaxProblem ? why[..MaxProblem] : why;
        capture.Heard = Now;
        DeleteFile(PartOf(capture));
    }

    private void Change(string id, Action<ImageCapture> change)
    {
        lock (file.Gate)
        {
            var saved = file.Read();
            if (saved.Captures.FirstOrDefault(c => c.Id == id) is { } capture)
            {
                change(capture);
                file.Save(saved);
            }
        }
    }

    private static string PartOf(ImageCapture capture) => capture.File + ".part";

    /// <summary>how many bytes are here</summary>
    public static long At(ImageCapture capture)
    {
        var part = new FileInfo(PartOf(capture));
        return part.Exists ? part.Length : 0;
    }

    /// <summary>add a piece at the end, false when it belongs somewhere else or another one is being written</summary>
    public async Task<bool> Add(ImageCapture capture, long at, Stream piece, CancellationToken stop)
    {
        if (!writing.TryAdd(capture.Id, true))
        {
            return false;
        }

        try
        {
            if (at != At(capture))
            {
                return false;
            }
            if (at == 0)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(capture.File)!);
            }

            await using var part = new FileStream(PartOf(capture), FileMode.Append, FileAccess.Write, FileShare.Read);
            await piece.CopyToAsync(part, stop);
            return true;
        }
        finally
        {
            writing.TryRemove(capture.Id, out _);
        }
    }

    /// <summary>every piece is here: check the file and add it to the images, null means it worked</summary>
    public async Task<string?> Finish(ImageCapture capture, long size, string hash, CancellationToken stop)
    {
        var part = PartOf(capture);
        if (size == 0 || At(capture) != size)
        {
            return "The image did not arrive whole.";
        }

        await using (var read = File.OpenRead(part))
        {
            var arrived = Convert.ToHexString(await SHA256.HashDataAsync(read, stop));
            if (!string.Equals(arrived, hash, StringComparison.OrdinalIgnoreCase))
            {
                return "The image changed on its way here.";
            }
        }

        try
        {
            File.Move(part, capture.File);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return $"The image could not be saved in {Path.GetDirectoryName(capture.File)}: {e.Message}";
        }

        lock (file.Gate)
        {
            var saved = file.Read();
            saved.Captures.RemoveAll(c => c.Id == capture.Id);
            saved.Images.Add(new WinImage
            {
                Id = capture.Id,
                Name = capture.Name,
                Os = capture.Os,
                From = capture.Computer,
                File = capture.File,
                Size = size,
                Hash = hash.ToUpperInvariant(),
                Software = capture.Software,
                By = capture.By,
                Captured = Now,
            });
            file.Save(saved);
        }
        return null;
    }

    private static string HashOf(string token) => Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(token)));

    [GeneratedRegex("[^A-Za-z0-9]+")]
    private static partial Regex NotPlain();
}
