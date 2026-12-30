using System;
using System.IO;
using System.IO.Pipes;
using System.Net;
using System.Net.Http;
using System.Runtime.Serialization;
using System.Security;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;

namespace RabbidLab.Client;

/// <summary>the service's end. Everybody signed in here may ask, nobody over the network</summary>
internal static partial class Pipe
{
    private const int MostPipes = 4;
    private const int BufferSize = 64 * 1024;
    private const int LongestTitle = 60;

    private static readonly TimeSpan AskWithin = TimeSpan.FromSeconds(20);
    private static readonly PipeSecurity WhoMayAsk = MakeSecurity();

    private static CancellationTokenSource? waiting;

    /// <summary>waits for the next round, true when Check in now cut it short</summary>
    public static async Task<bool> Wait(TimeSpan wait, CancellationToken stop)
    {
        using var now = CancellationTokenSource.CreateLinkedTokenSource(stop);
        Interlocked.Exchange(ref waiting, now);
        try
        {
            await Task.Delay(wait, now.Token).ConfigureAwait(false);
            return false;
        }
        catch (TaskCanceledException)
        {
            return !stop.IsCancellationRequested;
        }
        finally
        {
            Interlocked.CompareExchange(ref waiting, null, now);
        }
    }

    /// <summary>starts the next round now</summary>
    public static void Nudge()
    {
        try
        {
            waiting?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // it just started by itself
        }
    }

    public static async Task Listen(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                var pipe = await WaitForSomebody(stop).ConfigureAwait(false);
                _ = Task.Run(() => Serve(pipe, stop));
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // all of them in use, or somebody else has the name
                await Task.WhenAny(Task.Delay(TimeSpan.FromSeconds(2), stop)).ConfigureAwait(false);
            }
        }
    }

    private static async Task<NamedPipeServerStream> WaitForSomebody(CancellationToken stop)
    {
        var pipe = new NamedPipeServerStream(
            Name,
            PipeDirection.InOut,
            MostPipes,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous,
            BufferSize,
            BufferSize,
            WhoMayAsk);
        try
        {
            await pipe.WaitForConnectionAsync(stop).ConfigureAwait(false);
            return pipe;
        }
        catch
        {
            pipe.Dispose();
            throw;
        }
    }

    private static PipeSecurity MakeSecurity()
    {
        var security = new PipeSecurity();
        Add(WellKnownSidType.NetworkSid, PipeAccessRights.FullControl, AccessControlType.Deny);
        Add(WellKnownSidType.AuthenticatedUserSid, PipeAccessRights.ReadWrite, AccessControlType.Allow);
        Add(WellKnownSidType.LocalSystemSid, PipeAccessRights.FullControl, AccessControlType.Allow);
        return security;

        void Add(WellKnownSidType who, PipeAccessRights rights, AccessControlType type) =>
            security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(who, null), rights, type));
    }

    private static async Task Serve(NamedPipeServerStream pipe, CancellationToken stop)
    {
        using (pipe)
        {
            PipeAnswer answer;
            try
            {
                var ask = ReadAsk(pipe);
                answer = await Answer(ask, pipe, stop).ConfigureAwait(false);
            }
            catch (Exception e) when (e is IOException or SerializationException or InvalidDataException or InvalidOperationException)
            {
                answer = new PipeAnswer { Error = "The request didn't come through. Try again." };
            }

            try
            {
                Write(pipe, answer);
            }
            catch (Exception e) when (e is IOException or InvalidOperationException)
            {
                // the window closed first
            }
        }
    }

    // hangs up on a program that connects and says nothing, four of those would use up every pipe
    private static PipeAsk? ReadAsk(NamedPipeServerStream pipe)
    {
        using var hangUp = new Timer(_ => HangUp(pipe), null, AskWithin, Timeout.InfiniteTimeSpan);
        return Read<PipeAsk>(pipe);
    }

    private static void HangUp(NamedPipeServerStream pipe)
    {
        try
        {
            pipe.Disconnect();
        }
        catch (Exception e) when (e is InvalidOperationException or IOException)
        {
            // already gone
        }
    }

    private static async Task<PipeAnswer> Answer(PipeAsk? ask, NamedPipeServerStream pipe, CancellationToken stop)
    {
        // from Windows, the message could say anything
        var person = PersonOn(pipe);
        switch (ask?.Do)
        {
            case "checkin":
                Nudge();
                return new PipeAnswer { Ok = true };
            case "unblock":
                return NetBlock.WithCode(ask.Code, person);
            case "unblock-admin":
                return NetBlock.AsAdmin(IsAdministrator(pipe), person);
            case "help" when ask.Help is not null:
                return await SendHelp(ask.Help, person, stop).ConfigureAwait(false);
            default:
                return new PipeAnswer { Error = "Not understood." };
        }
    }

    private static string? PersonOn(NamedPipeServerStream pipe)
    {
        try
        {
            return pipe.GetImpersonationUserName();
        }
        catch (IOException)
        {
            return null;
        }
    }

    // only counts when Windows already asked them for it
    private static bool IsAdministrator(NamedPipeServerStream pipe)
    {
        var isAdministrator = false;
        try
        {
            pipe.RunAsClient(() =>
            {
                using var person = WindowsIdentity.GetCurrent();
                isAdministrator = new WindowsPrincipal(person).IsInRole(WindowsBuiltInRole.Administrator);
            });
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or UnauthorizedAccessException or SecurityException)
        {
            // Windows won't say, so no
        }

        return isAdministrator;
    }

    private static async Task<PipeAnswer> SendHelp(HelpRequest help, string? person, CancellationToken stop)
    {
        Identity? identity;
        try
        {
            identity = Identity.Load();
        }
        catch (IdentityUnreadableException)
        {
            return new PipeAnswer
            {
                Error = "The client cannot read its credentials, so the request can't be sent. Reinstall the client, or contact your IT team.",
            };
        }

        var settings = Settings.Read();
        if (settings.Server is null || identity is null)
        {
            return new PipeAnswer { Error = "This computer isn't connected to a server, so the request can't be sent." };
        }

        help.User = UserOf(help, person);
        try
        {
            using var api = new ServerApi(settings.Server, settings.Fingerprint, TimeSpan.FromSeconds(90));
            var (code, error) = await api.PostSaying("api/clients/help", help, identity.Key, stop).ConfigureAwait(false);
            if (code == HttpStatusCode.Unauthorized && error is not null)
            {
                return new PipeAnswer { Error = "This computer isn't let into Rabbid Lab yet, so the request can't be sent." };
            }
            if (error is not null)
            {
                return new PipeAnswer { Error = error };
            }
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException)
        {
            return new PipeAnswer
            {
                Error = "Couldn't reach the server, so the request wasn't sent. "
                    + "Try again in a few minutes, or contact your IT team another way.",
            };
        }

        NoteHelp(help);
        return new PipeAnswer { Ok = true };
    }

    // Windows' name for them, with the domain from the window when it's the same person
    private static string? UserOf(HelpRequest help, string? person)
    {
        if (string.IsNullOrEmpty(person))
        {
            return help.User;
        }

        var isSame = help.User?.EndsWith("\\" + person, StringComparison.OrdinalIgnoreCase) == true;
        return isSame ? help.User : person;
    }

    private static void NoteHelp(HelpRequest help)
    {
        var title = help.Title.Length > LongestTitle ? help.Title.Substring(0, LongestTitle - 3) + "…" : help.Title;
        var pictures = help.Pictures.Count switch
        {
            0 => "",
            1 => ", with a picture of the screen",
            _ => $", with pictures of {help.Pictures.Count} screens",
        };
        Logbook.Add("message", "ok", "Asked IT for help", $"\"{title}\"{pictures}.");
        try
        {
            Status.Read()?.Save();
        }
        catch (IOException)
        {
            // written with the next round
        }
    }
}
