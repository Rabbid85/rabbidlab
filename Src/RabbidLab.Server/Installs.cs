using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace RabbidLab.Server;

/// <summary>the computers Windows is going on. Each has a token that's given out once, only its hash is saved</summary>
public sealed partial class Installs(DataFolder folder, TimeProvider clock)
{
    public const string Waiting = "waiting";
    public const string Restarting = "restarting";
    public const string Erasing = "erasing";
    public const string Downloading = "downloading";
    public const string Applying = "applying";
    public const string Starting = "starting";
    public const string Done = "done";
    public const string Failed = "failed";
    public const string Skipped = "skipped";

    public const int Keep = 300;
    public const int MaxName = 15;
    public const int MaxProblem = 500;
    public static readonly TimeSpan KeepFor = TimeSpan.FromDays(7);

    /// <summary>from Approve or Reimage to the new Windows, a computer that's off gets a day to come back</summary>
    public static readonly TimeSpan Life = TimeSpan.FromHours(48);

    private const int TokenLength = 64;
    private const int TicketLength = 48;

    // the answer to a first join can get lost, so its token works a bit longer
    private static readonly TimeSpan JoinAgain = TimeSpan.FromHours(1);

    private static readonly string[] ToolStates = [Erasing, Downloading, Applying, Starting];

    private readonly JsonFile<InstallsFile> file = folder.Json<InstallsFile>("installs.json", JsonStyle.Indented);

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public static bool Going(Install install) => install.State is not (Done or Failed or Skipped);

    /// <summary>the imaging tool was at work, so the token can be the new Windows' and not the old one's</summary>
    public static bool HasWindows(Install install) => ToolStates.Contains(install.State);

    /// <summary>goes after "it is" or "it was"</summary>
    public static string Doing(Install install) => install.State switch
    {
        Waiting => "getting ready",
        Restarting => "restarting into the imaging tool",
        Erasing => "erasing the disk",
        Downloading => $"downloading the image, {install.Percent}%",
        Applying => $"applying the image, {install.Percent}%",
        Starting => "starting Windows for the first time",
        Done => "done",
        _ => "stopped",
    };

    /// <summary>why this computer is never erased: it's a server, or this console runs on it</summary>
    public static string? Never(Client client)
    {
        if (DcSettings.KindOf(client.Os) == "server")
        {
            return $"{client.Computer} is a server";
        }

        var isThisServer = string.Equals(client.Computer.Split('.')[0], Environment.MachineName, StringComparison.OrdinalIgnoreCase);
        return isThisServer ? $"{Product.Title} runs on {client.Computer}" : null;
    }

    /// <summary>what Windows and AD won't take as a name</summary>
    public static string? NameProblem(string name)
    {
        if (name.Length == 0)
        {
            return "Enter a name for the computer.";
        }

        if (name.Length > MaxName)
        {
            return $"Computer names can be up to {MaxName} characters.";
        }

        return !ComputerName().IsMatch(name) || name.All(char.IsAsciiDigit)
            ? "Computer names can have letters, digits and hyphens. They cannot start or end with a hyphen or be only digits."
            : null;
    }

    /// <summary>how big a disk has to be, the image is on it next to what it unpacks to</summary>
    public static long Room(long image) => image * 7 / 2 + 10L * 1024 * 1024 * 1024;

    public static string NewTicket() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(TicketLength / 2));

    public IReadOnlyList<Install> All()
    {
        lock (file.Gate)
        {
            return [.. file.Read().Installs.OrderByDescending(install => install.Started)];
        }
    }

    public Install? Find(string? id)
    {
        lock (file.Gate)
        {
            return file.Read().Installs.Find(install => install.Id == id);
        }
    }

    /// <summary>the computers a job run reimages</summary>
    public IReadOnlyList<Install> Of(string run)
    {
        lock (file.Gate)
        {
            return file.Read().Installs.FindAll(install => !install.New && install.Run == run);
        }
    }

    /// <summary>ids in Devices that Windows is going on right now</summary>
    public IReadOnlySet<string> Busy()
    {
        lock (file.Gate)
        {
            return file.Read().Installs.Where(Going).Select(install => install.Client).OfType<string>().ToHashSet();
        }
    }

    /// <summary>gives back the token, this is the only time anybody sees it</summary>
    public string Begin(Install install)
    {
        var token = NewToken();
        lock (file.Gate)
        {
            var now = Now;
            install.Id = Ids.New();
            install.TokenHash = HashOf(token);
            install.State = Waiting;
            install.Started = now;
            install.Heard = now;

            var saved = file.Read();
            saved.Installs.Insert(0, install);
            var tooMany = saved.Installs.Where(other => !Going(other)).Skip(Keep).ToHashSet();
            saved.Installs.RemoveAll(other => tooMany.Contains(other) || (!Going(other) && other.Finished < now - KeepFor));
            file.Save(saved);
        }

        return token;
    }

    /// <summary>a new computer asks until it has its token, so each time it gets another one. Null once it started</summary>
    public string? Renew(string id)
    {
        var token = NewToken();
        var renewed = Change(id, install => install.State == Waiting, install =>
        {
            install.TokenHash = HashOf(token);
            install.Heard = Now;
        });
        return renewed is null ? null : token;
    }

    /// <summary>while it's going on</summary>
    public Install? ByToken(string? token) => WithToken(token, install => Going(install) && Now - install.Started < Life);

    /// <summary>for a client that joins with the token</summary>
    public Install? ForJoin(string? token) =>
        WithToken(token, install => HasWindows(install) || (install.State == Done && Now - install.Finished < JoinAgain));

    /// <summary>a computer that's about to be reimaged may download the boot image with this</summary>
    public bool Admits(string ticket)
    {
        lock (file.Gate)
        {
            return ticket.Length == TicketLength && file.Read().Installs.Exists(install => install.State == Waiting && install.Ticket == ticket);
        }
    }

    /// <summary>what the imaging tool says it's doing</summary>
    public void Say(string id, string? state, int percent) => Change(id, Going, install =>
    {
        install.State = state is not null && ToolStates.Contains(state) ? state : install.State;
        install.Percent = Math.Clamp(percent, 0, 100);
        install.Heard = Now;
    });

    /// <summary>it took its job and restarts into the imaging tool</summary>
    public void Restarted(string id) => Change(id, install => install.State == Waiting, install =>
    {
        install.State = Restarting;
        install.Heard = Now;
    });

    public void SetRun(string id, string run) => Change(id, _ => true, install => install.Run = run);

    public Install? Fail(string id, string why) => End(id, Failed, why);

    /// <summary>it was off or somebody is signed in, so it stays as it is</summary>
    public Install? Leave(string id, string why) => End(id, Skipped, why);

    /// <summary>the new Windows' client connected</summary>
    public Install? Joined(string id, string client) => Change(id, Going, install =>
    {
        install.State = Done;
        install.Client = client;
        install.Finished = Now;
    });

    public Install? Remove(string id)
    {
        lock (file.Gate)
        {
            var saved = file.Read();
            if (saved.Installs.Find(install => install.Id == id) is not { } removed)
            {
                return null;
            }

            saved.Installs.Remove(removed);
            file.Save(saved);
            return removed;
        }
    }

    /// <summary>a new computer came back from the boot media. Clears its old tries and says how the last one went, null when there was none</summary>
    public string? StartedAgain(string serial, string? mac)
    {
        lock (file.Gate)
        {
            var saved = file.Read();
            var tries = saved.Installs.FindAll(install => install.New && install.State != Done && install.Serial == serial && install.Mac == mac);
            if (tries.Exists(install => install.State == Starting))
            {
                return "Windows was installed, and then it started from the boot media again. Remove the boot media and restart it.";
            }

            if (tries.MaxBy(install => install.Started) is not { } last)
            {
                return null;
            }

            saved.Installs.RemoveAll(tries.Contains);
            file.Save(saved);
            return last.Problem ?? $"It started again while it was {Doing(last)}.";
        }
    }

    /// <summary>gives up on the ones that went quiet, and gives those back</summary>
    public IReadOnlyList<Install> Sweep()
    {
        List<Install> quiet;
        lock (file.Gate)
        {
            quiet = file.Read().Installs.FindAll(install => Going(install) && Now - install.Heard > Patience(install));
        }

        return [.. quiet.Select(install => Fail(install.Id, WhyQuiet(install))).OfType<Install>()];
    }

    private static TimeSpan Patience(Install install)
    {
        // reimaging waits for a computer that's off
        if (install.State == Waiting && !install.New)
        {
            return Life;
        }

        return TimeSpan.FromHours(install.State == Starting ? 2 : 1);
    }

    private static string WhyQuiet(Install install) => install.State switch
    {
        Waiting => "The computer did not start installing.",
        Restarting => "The computer restarted and never connected from the imaging tool. If its Windows is running, nothing on it was changed.",
        Starting => "Windows is on the disk, but its client has not connected. Check that the computer is on and on the network. If it is pending approval in Devices, approve it there.",
        _ => $"The computer stopped responding while it was {Doing(install)}. Start it from boot media to try again.",
    };

    private Install? End(string id, string state, string why) => Change(id, Going, install =>
    {
        install.State = state;
        install.Problem = why.Length > MaxProblem ? why[..MaxProblem] : why;
        install.Finished = Now;
        install.TokenHash = "";
    });

    private Install? Change(string id, Func<Install, bool> when, Action<Install> change)
    {
        lock (file.Gate)
        {
            var saved = file.Read();
            if (saved.Installs.Find(install => install.Id == id) is not { } found || !when(found))
            {
                return null;
            }

            change(found);
            file.Save(saved);
            return found;
        }
    }

    private Install? WithToken(string? token, Func<Install, bool> when)
    {
        if (token is not { Length: TokenLength })
        {
            return null;
        }

        var hash = Encoding.ASCII.GetBytes(HashOf(token));
        lock (file.Gate)
        {
            return file.Read().Installs.Find(install =>
                when(install) && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(install.TokenHash), hash));
        }
    }

    private static string NewToken() => Convert.ToHexString(RandomNumberGenerator.GetBytes(TokenLength / 2));

    private static string HashOf(string token) => Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(token)));

    [GeneratedRegex("^[A-Za-z0-9]([A-Za-z0-9-]*[A-Za-z0-9])?$")]
    private static partial Regex ComputerName();
}
