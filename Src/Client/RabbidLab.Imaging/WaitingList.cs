using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Threading.Tasks;

namespace RabbidLab.Imaging;

/// <summary>keeps this computer in the server's list of new computers: hello once, then that it's still here</summary>
internal sealed class WaitingList : IDisposable
{
    private readonly Media media;
    private readonly ThisComputer computer;
    private readonly HttpClient http;
    private string? server;
    private Ticket? ticket;

    // something answered with another key
    private bool hasMetStranger;

    public WaitingList(Media media, ThisComputer computer)
    {
        this.media = media;
        this.computer = computer;
        http = ServerApi.MakeClient(media, TimeSpan.FromSeconds(8), isTrusted => hasMetStranger |= !isTrusted);
    }

    /// <summary>tells the server once and returns what to show</summary>
    public async Task<Status> Report()
    {
        computer.ReadMac();
        if (!IsConnected())
        {
            return computer.Mac is null
                ? new Status("No network adapter found", "Windows PE has no driver for this computer's network adapter.", Describe())
                : new Status("Waiting for a network connection", "Plug in a network cable.", Describe());
        }

        hasMetStranger = false;
        string[] addresses = server is null ? [.. media.Servers] : [server];
        foreach (var address in addresses)
        {
            try
            {
                var status = ticket is null ? await SayHello(address) : await SayStillHere(address, ticket);
                if (status is not null)
                {
                    return status;
                }
            }
            catch (Exception e) when (ServerApi.IsNoAnswer(e))
            {
                // the next address, or the next time
            }
        }

        server = null;
        return hasMetStranger
            ? new Status(
                $"{media.Name} was not trusted",
                "The server that answered has a different certificate than this boot media. Make new boot media in Rabbid Lab.",
                Describe())
            : new Status(
                $"Looking for {media.Name}",
                "It has not answered yet. Check that this computer is on a network that can reach the server.",
                Describe());
    }

    /// <summary>says hello again next time, as a computer that waits</summary>
    public void StartOver() => ticket = null;

    public void Dispose() => http.Dispose();

    private static bool IsConnected() => NetworkInterface.GetAllNetworkInterfaces()
        .Any(network => network.OperationalStatus == OperationalStatus.Up && ThisComputer.IsNetworkCard(network));

    // null when this address didn't take it
    private async Task<Status?> SayHello(string address)
    {
        var (code, answer) = await ServerApi.Ask<Ticket>(http, address + "/api/imaging/start/hello", computer);
        if (answer is not null)
        {
            ticket = answer;
            server = address;
            return Waiting();
        }

        return code == (HttpStatusCode) 429
            ? new Status($"{media.Name} is not taking more computers now", "It tries again by itself.", Describe())
            : null;
    }

    private async Task<Status?> SayStillHere(string address, Ticket known)
    {
        var (code, answer) = await ServerApi.Ask<WaitingAnswer>(http, address + "/api/imaging/start/still", known);
        if (answer is not null)
        {
            return answer.State == "removed" ? Removed() : Waiting(answer.State == "install" ? answer.Token : null);
        }

        if (code != HttpStatusCode.NotFound)
        {
            return null;
        }

        // the server was restarted and forgot it
        StartOver();
        return Waiting();
    }

    private Status Waiting(string? token = null) => new(
        $"Connected to {media.Name}",
        Describe(),
        "Waiting in Rabbid Lab, under Imaging, New computers.",
        "Nothing on this computer has been changed.")
    {
        IsWaiting = true,
        Token = token,
    };

    private Status Removed() => new(
        "Removed from Rabbid Lab",
        "This computer was removed from the list of new computers. Turn it off, or start it again to add it back.",
        Describe())
    {
        IsRemoved = true,
    };

    private string Describe()
    {
        string[] parts =
        [
            computer.Name,
            computer.Serial is null ? "" : $"serial {computer.Serial}",
            computer.Mac is null ? "" : $"MAC address {computer.Mac}",
        ];
        return string.Join(", ", parts.Where(part => part.Length > 0));
    }
}
