using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Security;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Threading.Tasks;

namespace RabbidLab.Client;

/// <summary>HTTPS to the server. With a fingerprint (Group Policy or installer) the cert or its key must match it (Pin); without one the cert must be trusted by Windows.</summary>
internal sealed class ServerApi : IDisposable
{
    private readonly HttpClient http;

    /// <summary>The server answered with a certificate this computer doesn't accept.</summary>
    public bool Untrusted { get; private set; }

    /// <summary>The key fingerprint of the certificate the server showed and this computer accepted.</summary>
    public string? Key { get; private set; }

    /// <summary>The key fingerprint of the certificate the server showed, accepted or not (for Vouch, which checks it itself).</summary>
    public string? Shown { get; private set; }

    /// <summary>looking: accept any cert and just record it (Shown). Only for asking the server to vouch for a changed key; the answer is trusted only if its signature verifies.</summary>
    public ServerApi(string server, string? fingerprint, TimeSpan? timeout = null, bool looking = false)
    {
        // WebRequestHandler, not HttpClientHandler: its cert callback needs .NET Framework 4.7.1 and this runs on 4.6.2.
        var handler = new WebRequestHandler
        {
            ServerCertificateValidationCallback = (_, shown, _, errors) =>
            {
                var certificate = shown?.GetRawCertData();
                Shown = certificate is not null ? Pin.OfKey(certificate) : null;
                if (looking)
                {
                    return certificate is not null;
                }
                var ok = fingerprint is null ? errors == SslPolicyErrors.None : certificate is not null && Pin.Matches(certificate, fingerprint);
                Untrusted = !ok;
                Key = ok && certificate is not null ? Pin.OfKey(certificate) : null;
                return ok;
            },
        };
        http = new HttpClient(handler) { BaseAddress = new Uri(server + "/"), Timeout = timeout ?? TimeSpan.FromSeconds(30) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"RabbidLab-Client/{Agent.Version}");
    }

    /// <summary>Sends the body as JSON and reads the answer, or null when it isn't one.</summary>
    public async Task<(HttpStatusCode Code, T? Answer)> Post<T>(string path, object body, string? authorization, CancellationToken stop) where T : class
    {
        using var response = await Send(HttpMethod.Post, path, body, authorization, stop).ConfigureAwait(false);
        return (response.StatusCode, response.IsSuccessStatusCode ? await Read<T>(response).ConfigureAwait(false) : null);
    }

    /// <summary>Reads an answer to a GET, or null when there isn't one.</summary>
    public async Task<(HttpStatusCode Code, T? Answer)> Get<T>(string path, string? authorization, CancellationToken stop) where T : class
    {
        using var response = await Send(HttpMethod.Get, path, null, authorization, stop).ConfigureAwait(false);
        return (response.StatusCode, response.IsSuccessStatusCode ? await Read<T>(response).ConfigureAwait(false) : null);
    }

    /// <summary>Sends the body as JSON; when the server says no, what it said ({ error }), for the person who asked.</summary>
    public async Task<(HttpStatusCode Code, string? Error)> PostSaying(string path, object body, string? authorization, CancellationToken stop)
    {
        using var response = await Send(HttpMethod.Post, path, body, authorization, stop).ConfigureAwait(false);
        if (response.IsSuccessStatusCode)
        {
            return (response.StatusCode, null);
        }
        return (response.StatusCode, (await Read<Said>(response).ConfigureAwait(false))?.Error ?? $"The server returned HTTP {(int) response.StatusCode}.");
    }

    // One request: its body as JSON when it has one, and signed when this computer has its identity.
    private async Task<HttpResponseMessage> Send(HttpMethod method, string path, object? body, string? authorization, CancellationToken stop)
    {
        using var request = new HttpRequestMessage(method, path);
        if (body is not null)
        {
            using var json = new MemoryStream();
            new DataContractJsonSerializer(body.GetType()).WriteObject(json, body);
            request.Content = new ByteArrayContent(json.ToArray());
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        }
        if (authorization is not null)
        {
            request.Headers.TryAddWithoutValidation("Authorization", authorization);
        }
        return await http.SendAsync(request, stop).ConfigureAwait(false);
    }

    // The answer as JSON, or null when it isn't that.
    private static async Task<T?> Read<T>(HttpResponseMessage response) where T : class
    {
        try
        {
            using var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
            return (T?) new DataContractJsonSerializer(typeof(T)).ReadObject(stream);
        }
        catch (SerializationException)
        {
            return null;
        }
    }

    /// <summary>Downloads a file to the path given.</summary>
    public async Task<bool> Download(string path, string to, CancellationToken stop)
    {
        using var response = await http.GetAsync(path, HttpCompletionOption.ResponseHeadersRead, stop).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            return false;
        }
        using var file = File.Create(to);
        await (await response.Content.ReadAsStreamAsync().ConfigureAwait(false)).CopyToAsync(file).ConfigureAwait(false);
        return true;
    }

    public void Dispose() => http.Dispose();
}

[DataContract]
internal sealed class JoinRequest
{
    [DataMember(Name = "computer")] public string Computer { get; set; } = "";
    [DataMember(Name = "os")] public string? Os { get; set; }
    [DataMember(Name = "version")] public string? Version { get; set; }

    /// <summary>JoinProof: lets the server's own client in without approval.</summary>
    [DataMember(Name = "proof", EmitDefaultValue = false)] public string? Proof { get; set; }

    /// <summary>InstallTicket: this Windows was just installed by Rabbid Lab.</summary>
    [DataMember(Name = "ticket", EmitDefaultValue = false)] public string? Ticket { get; set; }
}

[DataContract]
internal sealed class JoinAnswer
{
    [DataMember(Name = "id")] public string Id { get; set; } = "";
    [DataMember(Name = "secret")] public string Secret { get; set; } = "";
    [DataMember(Name = "approved")] public bool Approved { get; set; }
    [DataMember(Name = "version")] public string? Version { get; set; }
}

[DataContract]
internal sealed class CheckInRequest
{
    [DataMember(Name = "computer")] public string Computer { get; set; } = "";
    [DataMember(Name = "os")] public string? Os { get; set; }
    [DataMember(Name = "version")] public string? Version { get; set; }
    [DataMember(Name = "user")] public string? User { get; set; }

    /// <summary>The hash in the uninstall code's check this computer holds, so the server knows whether its code works here.</summary>
    [DataMember(Name = "code", EmitDefaultValue = false)] public string? Code { get; set; }

    /// <summary>When the uninstall code was last typed on this computer, as ISO 8601.</summary>
    [DataMember(Name = "codeUsed", EmitDefaultValue = false)] public string? CodeUsed { get; set; }

    /// <summary>Errors waiting to be told (Problems.cs); left out when there are none.</summary>
    [DataMember(Name = "problems", EmitDefaultValue = false)] public System.Collections.Generic.List<ProblemReport>? Problems { get; set; }

    /// <summary>The fixed drives as they are now (Inventory.Drives), so disk alerts never wait for the daily inventory.</summary>
    [DataMember(Name = "disks", EmitDefaultValue = false)] public System.Collections.Generic.List<DiskReport>? Disks { get; set; }

    /// <summary>Whether this computer is a domain controller: it goes in Domain controllers by itself, and blocking its network is warned about.</summary>
    [DataMember(Name = "dc")] public bool Dc { get; set; }

    /// <summary>Whether this computer is a laptop or a tablet: it goes in Laptops by itself.</summary>
    [DataMember(Name = "laptop")] public bool Laptop { get; set; }

    /// <summary>The version this computer went back from, until a newer one works (Rollback).</summary>
    [DataMember(Name = "failed", EmitDefaultValue = false)] public string? Failed { get; set; }

    /// <summary>Whether this computer's network is blocked now (NetBlock), since when and why, as it has them.</summary>
    [DataMember(Name = "blocked")] public bool Blocked { get; set; }
    [DataMember(Name = "blockedSince", EmitDefaultValue = false)] public string? BlockedSince { get; set; }
    [DataMember(Name = "blockedWhy", EmitDefaultValue = false)] public string? BlockedWhy { get; set; }

    /// <summary>It was unblocked at the computer since the server last heard: with its code, or by an administrator; and when.</summary>
    [DataMember(Name = "opened", EmitDefaultValue = false)] public string? Opened { get; set; }
    [DataMember(Name = "openedAt", EmitDefaultValue = false)] public string? OpenedAt { get; set; }
}

[DataContract]
internal sealed class CheckInAnswer
{
    [DataMember(Name = "approved")] public bool Approved { get; set; }

    /// <summary>The server rejected this computer while it waited to be let in; absent from servers before 1.1.537.</summary>
    [DataMember(Name = "rejected")] public bool Rejected { get; set; }
    [DataMember(Name = "version")] public string? Version { get; set; }

    /// <summary>Until when the server allows uninstalling, as ISO 8601; null while it's locked.</summary>
    [DataMember(Name = "removalUntil")] public string? RemovalUntil { get; set; }

    /// <summary>The server ordered the client to uninstall itself.</summary>
    [DataMember(Name = "uninstall")] public bool Uninstall { get; set; }

    /// <summary>The check for this computer's uninstall code (UninstallCode): "salt:hash".</summary>
    [DataMember(Name = "code")] public string? Code { get; set; }

    /// <summary>After how many days without the server the uninstall lock lets go; 0 for never.</summary>
    [DataMember(Name = "unlockAfterDays")] public int? UnlockAfterDays { get; set; }

    /// <summary>The public half of the server's identity key, kept while this computer trusts the server (Vouch.cs).</summary>
    [DataMember(Name = "identity")] public IdentityKey? Identity { get; set; }

    /// <summary>The key fingerprint of the server's own HTTPS certificate: a computer without a fingerprint pins it when it is the key it was shown. Absent from servers before 1.1.528.</summary>
    [DataMember(Name = "tls")] public string? Tls { get; set; }

    /// <summary>The lab's name, accent and icon hash for the client window. Missing from servers before 1.1.405.</summary>
    [DataMember(Name = "lab")] public LabLook? Lab { get; set; }

    /// <summary>Ask IT for help, as Settings, Help requests has it.</summary>
    [DataMember(Name = "help")] public HelpLook? Help { get; set; }

    /// <summary>The programs to look for (Watch.cs); absent from servers before 1.1.505, and for a computer not approved yet.</summary>
    [DataMember(Name = "watch")] public WatchList? Watch { get; set; }

    /// <summary>Whether the server wants this computer's network blocked, and why; absent from servers before 1.1.506.</summary>
    [DataMember(Name = "block")] public bool? Block { get; set; }
    [DataMember(Name = "blockWhy")] public string? BlockWhy { get; set; }
}

[DataContract]
internal sealed class Said
{
    [DataMember(Name = "error")] public string? Error { get; set; }
}

[DataContract]
internal sealed class LabIcon
{
    /// <summary>A PNG or SVG data URI, or null when the lab has none of its own.</summary>
    [DataMember(Name = "icon")] public string? Icon { get; set; }
}

/// <summary>Ask IT for help, as the client sends it on to the server (HelpRequests on the server).</summary>
[DataContract]
internal sealed class HelpRequest
{
    [DataMember(Name = "title")] public string Title { get; set; } = "";
    [DataMember(Name = "detail")] public string? Detail { get; set; }
    [DataMember(Name = "user")] public string? User { get; set; }
    [DataMember(Name = "pictures")] public System.Collections.Generic.List<HelpPictureData> Pictures { get; set; } = new();
    [DataMember(Name = "facts")] public System.Collections.Generic.List<HelpFactData> Facts { get; set; } = new();
}

[DataContract]
internal sealed class HelpPictureData
{
    [DataMember(Name = "name")] public string Name { get; set; } = "";

    /// <summary>The PNG or JPEG as base64.</summary>
    [DataMember(Name = "data")] public string Data { get; set; } = "";
}

[DataContract]
internal sealed class HelpFactData
{
    [DataMember(Name = "label")] public string Label { get; set; } = "";
    [DataMember(Name = "value")] public string Value { get; set; } = "";
}

[DataContract]
internal sealed class IdentityKey
{
    [DataMember(Name = "modulus")] public string Modulus { get; set; } = "";
    [DataMember(Name = "exponent")] public string Exponent { get; set; } = "";
}

[DataContract]
internal sealed class VouchRequest
{
    [DataMember(Name = "nonce")] public string Nonce { get; set; } = "";
}

[DataContract]
internal sealed class VouchAnswer
{
    [DataMember(Name = "modulus")] public string Modulus { get; set; } = "";
    [DataMember(Name = "exponent")] public string Exponent { get; set; } = "";
    [DataMember(Name = "tls")] public string Tls { get; set; } = "";
    [DataMember(Name = "sig")] public string Sig { get; set; } = "";
}
