using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.NetworkInformation;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Threading;
using System.Threading.Tasks;
using RabbidLab.Client;

namespace RabbidLab.Imaging;

/// <summary>server.json, put on the boot media when it was made: the server's name, its addresses, and the key it is trusted by.</summary>
[DataContract]
internal sealed class Media
{
    [DataMember(Name = "name")] public string Name { get; set; } = "";
    [DataMember(Name = "key")] public string Key { get; set; } = "";
    [DataMember(Name = "servers")] public List<string> Servers { get; set; } = new();

    public static Media Read(string folder)
    {
        using var file = File.OpenRead(Path.Combine(folder, "server.json"));
        return (Media) new DataContractJsonSerializer(typeof(Media)).ReadObject(file);
    }
}

[DataContract]
internal sealed class Ticket
{
    [DataMember(Name = "id")] public string Id { get; set; } = "";
    [DataMember(Name = "secret")] public string Secret { get; set; } = "";
}

[DataContract]
internal sealed class Answer
{
    [DataMember(Name = "state")] public string State { get; set; } = "";
    [DataMember(Name = "token")] public string? Token { get; set; }
}

/// <summary>What the screen shows: a title and the lines under it.</summary>
internal sealed class Say
{
    public Say(string title, params string[] lines) => (Title, Lines) = (title, lines);

    public string Title { get; }
    public string[] Lines { get; }
    public bool Waiting { get; set; }

    /// <summary>Removed in Rabbid Lab: it stops asking.</summary>
    public bool Over { get; set; }

    /// <summary>Approved in Rabbid Lab: the token of its install (DiskInstall.cs).</summary>
    public string? Token { get; set; }
}

/// <summary>This computer's line to the server: says hello once, then every few seconds that it is still here. It only talks to a server with the key on the boot media.</summary>
internal sealed class Link : IDisposable
{
    private readonly Media media;
    private readonly ThisComputer me;
    private readonly HttpClient http;
    private string? server;
    private Ticket? ticket;
    private bool stranger; // something answered with another key

    public Link(Media media, ThisComputer me)
    {
        (this.media, this.me) = (media, me);
        http = Client(media, ok => stranger |= !ok, TimeSpan.FromSeconds(8));
    }

    /// <summary>Requests to the server on the boot media, and to nothing else. seen is told whether what answered had its key.</summary>
    public static HttpClient Client(Media media, Action<bool> seen, TimeSpan limit)
    {
        ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
        // The key alone decides: the clock of a new computer is often wrong, and its Windows PE trusts no company certificate.
        var handler = new WebRequestHandler
        {
            ServerCertificateValidationCallback = (_, shown, _, _) =>
            {
                var ok = shown is not null && Pin.Matches(shown.GetRawCertData(), media.Key);
                seen(ok);
                return ok;
            },
        };
        var http = new HttpClient(handler) { Timeout = limit };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("RabbidLab-Imaging/1.0");
        return http;
    }

    /// <summary>One round: finds the server when it has none, says hello or that it is still here, and what to show.</summary>
    public async Task<Say> Round(CancellationToken stop)
    {
        if (!NetworkInterface.GetAllNetworkInterfaces().Any(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)))
        {
            me.ReadMac();
            return me.Mac is null ? new Say("No network adapter found", "Windows PE has no driver for this computer's network adapter.", Who())
                : new Say("Waiting for a network connection", "Plug in a network cable.", Who());
        }
        stranger = false;
        me.ReadMac();
        foreach (var address in server is null ? media.Servers : new List<string> { server })
        {
            try
            {
                if (ticket is null)
                {
                    var (code, made) = await Post<Ticket>(http, address + "/api/imaging/start/hello", me, stop).ConfigureAwait(false);
                    if (made is null)
                    {
                        if (code == (HttpStatusCode) 429)
                        {
                            return new Say($"{media.Name} is not taking more computers now", "It tries again by itself.", Who());
                        }
                        continue;
                    }
                    (ticket, server) = (made, address);
                    return Waits();
                }
                var (status, answer) = await Post<Answer>(http, address + "/api/imaging/start/still", ticket, stop).ConfigureAwait(false);
                if (answer?.State == "removed")
                {
                    return new Say("Removed from Rabbid Lab", "This computer was removed from the list of new computers. Turn it off, or start it again to add it back.", Who()) { Over = true };
                }
                if (answer is not null)
                {
                    var now = Waits();
                    now.Token = answer.State == "install" ? answer.Token : null;
                    return now;
                }
                if (status == HttpStatusCode.NotFound)
                {
                    ticket = null; // the server started again: say hello next time
                    return Waits();
                }
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or SerializationException && !stop.IsCancellationRequested)
            {
                // The next address, or the next round.
            }
        }
        server = null;
        return stranger ? new Say($"{media.Name} was not trusted", "The server that answered has a different certificate than this boot media. Make new boot media in Rabbid Lab.", Who())
            : new Say($"Looking for {media.Name}", "It has not answered yet. Check that this computer is on a network that can reach the server.", Who());
    }

    private Say Waits() => new($"Connected to {media.Name}", Who(), "Waiting in Rabbid Lab, under Imaging, New computers.", "Nothing on this computer has been changed.") { Waiting = true };

    private string Who() => string.Join(", ", new[] { me.Name, me.Serial is null ? "" : $"serial {me.Serial}", me.Mac is null ? "" : $"MAC address {me.Mac}" }.Where(x => x.Length > 0));

    public static async Task<(HttpStatusCode Code, T? Answer)> Post<T>(HttpClient http, string url, object body, CancellationToken stop) where T : class
    {
        using var json = new MemoryStream();
        new DataContractJsonSerializer(body.GetType()).WriteObject(json, body);
        using var content = new ByteArrayContent(json.ToArray());
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        using var response = await http.PostAsync(url, content, stop).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            return (response.StatusCode, null);
        }
        if (typeof(T) == typeof(object))
        {
            return (response.StatusCode, null);
        }
        using var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
        return (response.StatusCode, (T?) new DataContractJsonSerializer(typeof(T)).ReadObject(stream));
    }

    /// <summary>Says hello again at the next round, as a computer that is waiting.</summary>
    public void Again() => ticket = null;

    public void Dispose() => http.Dispose();
}
