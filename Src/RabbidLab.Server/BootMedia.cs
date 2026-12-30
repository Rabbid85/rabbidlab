using System.ComponentModel;
using System.Security.Cryptography;

namespace RabbidLab.Server;

/// <summary>what the boot media was made for, in Boot\boot.json. When any of it changes the media has to be made again</summary>
public sealed class BootFile
{
    public DateTime? Made { get; set; }
    public string Key { get; set; } = "";
    public string Tool { get; set; } = "";
    public List<string> Servers { get; set; } = [];
    public string IsoHash { get; set; } = "";
    public long IsoSize { get; set; }

    /// <summary>2 has both of Microsoft's boot managers on it</summary>
    public int Form { get; set; }

    public string WimHash { get; set; } = "";
    public long WimSize { get; set; }
}

/// <summary>Windows PE with the imaging tool, as an ISO and a WIM. It knows this server's addresses and key, never a password</summary>
public sealed partial class BootMedia(DataFolder folder, TimeProvider clock, IBootTools tools, ILogger<BootMedia> logger)
{
    private const int Form = 2;
    private const string NotHere = "Boot media can only be made on a Windows server.";
    private static readonly TimeSpan TicketLife = TimeSpan.FromHours(2);

    private readonly Lock gate = new();
    private readonly Dictionary<string, DateTimeOffset> tickets = [];
    private readonly JsonFile<BootFile> file = new(Path.Combine(FolderIn(folder), "boot.json"), JsonStyle.Indented);
    private string? step;
    private string? problem;
    private string toolStamp = "";
    private string toolHash = "";

    private static string FolderIn(DataFolder folder) => Directory.CreateDirectory(Path.Combine(folder.Path, "Boot")).FullName;

    public string Iso => Path.Combine(FolderIn(folder), "RabbidLab-Imaging.iso");

    /// <summary>for computers that don't trust Microsoft's 2011 certificate any more</summary>
    public string Iso2023 => Path.Combine(FolderIn(folder), "RabbidLab-Imaging-2023.iso");

    public string Wim => Path.Combine(FolderIn(folder), "RabbidLab-Boot.wim");

    public bool Supported => tools.Supported;

    public bool HasAdk => tools.Supported && tools.Adk() is not null;

    public bool HasKey => tools.Key() is not null;

    /// <summary>what it's doing now, null when nothing</summary>
    public string? Step
    {
        get
        {
            lock (gate)
            {
                return step;
            }
        }

        private set
        {
            lock (gate)
            {
                step = value;
            }
        }
    }

    /// <summary>why the last try failed</summary>
    public string? Problem
    {
        get
        {
            lock (gate)
            {
                return problem;
            }
        }
    }

    /// <summary>null when there is none, or it was made for another key, imaging tool or address</summary>
    public BootFile? Ready(string? address)
    {
        BootFile made;
        lock (file.Gate)
        {
            made = file.Read();
        }

        if (made.Made is null || made.Form != Form || made.Key != tools.Key() || made.Tool != ToolHash())
        {
            return null;
        }
        if (address is not null && !made.Servers.Contains(address, StringComparer.OrdinalIgnoreCase))
        {
            return null;
        }
        return File.Exists(Iso) && File.Exists(Iso2023) && File.Exists(Wim) ? made : null;
    }

    private string? ToolHash()
    {
        if (tools.Tool() is not { } tool)
        {
            return null;
        }

        // the page asks every few seconds, no need to read them all again each time
        var files = new DirectoryInfo(tool).GetFiles().OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase).ToList();
        var stamp = string.Join('|', files.Select(f => $"{f.FullName} {f.Length} {f.LastWriteTimeUtc.Ticks}"));
        lock (gate)
        {
            if (stamp != toolStamp)
            {
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                foreach (var one in files)
                {
                    hash.AppendData(File.ReadAllBytes(one.FullName));
                }
                toolHash = Convert.ToHexString(hash.GetHashAndReset());
                toolStamp = stamp;
            }
            return toolHash;
        }
    }

    /// <summary>null means it started, done gets the reason when it fails later</summary>
    public string? InstallAdk(Action<string?> done)
    {
        if (!tools.Supported)
        {
            return NotHere;
        }
        return HasAdk ? "The Windows ADK is already installed." : Start("Downloading the Windows ADK from Microsoft", DownloadAdk, done);
    }

    /// <summary>null means it started, done gets the reason when it fails later</summary>
    public string? Build(IReadOnlyList<string> servers, Action<string?> done)
    {
        if (!tools.Supported)
        {
            return NotHere;
        }
        if (!HasAdk)
        {
            return "Install the Windows ADK on this server first.";
        }
        if (!HasKey)
        {
            return "Boot media needs the console to use HTTPS. Set up a certificate for the console first.";
        }
        if (tools.Tool() is null)
        {
            return "The imaging tool is not on this server. Install Rabbid Lab again.";
        }
        if (servers.Count == 0)
        {
            return "This server has no address a new computer can reach.";
        }
        return Start("Copying Windows PE", stop => Make(servers, stop), done);
    }

    private string? Start(string firstStep, Func<CancellationToken, Task> work, Action<string?> done)
    {
        lock (gate)
        {
            if (step is not null)
            {
                return $"{step}. Wait for it to finish.";
            }
            step = firstStep;
            problem = null;
        }

        _ = Task.Run(async () =>
        {
            var why = await WhyFailed(work);
            lock (gate)
            {
                step = null;
                problem = why;
            }
            done(why);
        });
        return null;
    }

    private async Task<string?> WhyFailed(Func<CancellationToken, Task> work)
    {
        try
        {
            await work(CancellationToken.None);
            return null;
        }
        catch (BootProblem e)
        {
            return e.Message;
        }
        catch (OperationCanceledException e)
        {
            logger.LogWarning(e, "Making boot media stopped");
            return "It took too long and was stopped.";
        }
        catch (Exception e) when (e
            is IOException or UnauthorizedAccessException or HttpRequestException or InvalidOperationException or Win32Exception)
        {
            logger.LogWarning(e, "Making boot media stopped");
            return e.Message;
        }
    }

    /// <summary>lets one computer download the ISO or the boot image without a sign-in, for two hours</summary>
    public string Ticket()
    {
        var ticket = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(24));
        var now = clock.GetUtcNow();
        lock (gate)
        {
            foreach (var (old, until) in tickets)
            {
                if (until < now)
                {
                    tickets.Remove(old);
                }
            }
            tickets[ticket] = now + TicketLife;
        }
        return ticket;
    }

    public bool Admits(string ticket)
    {
        lock (gate)
        {
            return tickets.TryGetValue(ticket, out var until) && until > clock.GetUtcNow();
        }
    }

    private sealed class BootProblem(string message) : Exception(message);
}
