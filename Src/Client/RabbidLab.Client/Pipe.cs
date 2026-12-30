using System;
using System.IO;
using System.IO.Pipes;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Principal;
using System.Threading.Tasks;

namespace RabbidLab.Client;

/// <summary>what the windows ask the service. Do is checkin, help, unblock or unblock-admin</summary>
[DataContract]
internal sealed class PipeAsk
{
    [DataMember(Name = "do")] public string Do { get; set; } = "";
    [DataMember(Name = "code", EmitDefaultValue = false)] public string? Code { get; set; }
    [DataMember(Name = "help", EmitDefaultValue = false)] public HelpRequest? Help { get; set; }
}

[DataContract]
internal sealed class PipeAnswer
{
    [DataMember(Name = "ok")] public bool Ok { get; set; }
    [DataMember(Name = "error", EmitDefaultValue = false)] public string? Error { get; set; }
}

/// <summary>how the windows talk to the service, only that one talks to the server. One question, one answer</summary>
internal static partial class Pipe
{
    public const string Name = "RabbidLab.Client";

    private const string NoAnswer =
        "The Rabbid Lab Client service isn't answering. Restart the computer, or contact your IT team.";

    // six screens fit
    private const int LongestMessage = 48 * 1024 * 1024;
    private const int ConnectWithin = 3000;

    /// <summary>waits for the answer. A service that isn't there or stays silent is an answer with an error</summary>
    public static PipeAnswer Ask(PipeAsk ask, TimeSpan wait)
    {
        try
        {
            using var pipe = new NamedPipeClientStream(
                ".", Name, PipeDirection.InOut, PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
            pipe.Connect(ConnectWithin);
            if (IsOurService(pipe) && Exchange(pipe, ask, wait) is { } answer)
            {
                return answer;
            }
        }
        catch (Exception e) when (e is IOException or TimeoutException or UnauthorizedAccessException or InvalidOperationException)
        {
            // not there, or busy
        }

        return new PipeAnswer { Error = NoAnswer };
    }

    // a read on a pipe never times out, closing the pipe is what ends it
    private static PipeAnswer? Exchange(PipeStream pipe, PipeAsk ask, TimeSpan wait)
    {
        var exchange = Task.Run(() =>
        {
            Write(pipe, ask);
            return Read<PipeAnswer>(pipe);
        });

        try
        {
            return exchange.Wait(wait) ? exchange.Result : null;
        }
        catch (AggregateException)
        {
            return null;
        }
    }

    // any program could have made a pipe with our name first, and it would get the pictures of the screens
    private static bool IsOurService(PipeStream pipe)
    {
        try
        {
            return pipe.GetAccessControl().GetOwner(typeof(SecurityIdentifier)) is SecurityIdentifier owner
                && (owner.IsWellKnown(WellKnownSidType.LocalSystemSid) || owner.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid));
        }
        catch (Exception e) when (e is UnauthorizedAccessException or InvalidOperationException or IOException)
        {
            return false;
        }
    }

    private static void Write<T>(Stream pipe, T message)
    {
        using var json = new MemoryStream();
        new DataContractJsonSerializer(typeof(T)).WriteObject(json, message);
        pipe.Write(BitConverter.GetBytes((int) json.Length), 0, sizeof(int));
        json.Position = 0;
        json.CopyTo(pipe);
        pipe.Flush();
    }

    private static T? Read<T>(Stream pipe) where T : class
    {
        var length = BitConverter.ToInt32(Streams.ReadExactly(pipe, sizeof(int)), 0);
        if (length is <= 0 or > LongestMessage)
        {
            throw new InvalidDataException("Too big.");
        }

        using var json = new MemoryStream(Streams.ReadExactly(pipe, length));
        return (T?) new DataContractJsonSerializer(typeof(T)).ReadObject(json);
    }
}
