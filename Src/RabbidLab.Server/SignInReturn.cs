using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.WebUtilities;

namespace RabbidLab.Server;

/// <summary>where Microsoft sends the browser back to, on this computer only and for one sign-in</summary>
public sealed class SignInReturn : IDisposable
{
    private const int MostBytes = 16 * 1024;

    private static readonly TimeSpan RequestTime = TimeSpan.FromSeconds(5);

    private readonly List<TcpListener> listeners = [];
    private readonly byte[] state;
    private readonly TaskCompletionSource<Answer> answered = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>only an answer with this state counts</summary>
    public SignInReturn(string state)
    {
        this.state = Encoding.ASCII.GetBytes(state);
        var first = new TcpListener(IPAddress.Loopback, 0);
        first.Start();
        Port = ((IPEndPoint) first.LocalEndpoint).Port;
        listeners.Add(first);
        try
        {
            var second = new TcpListener(IPAddress.IPv6Loopback, Port);
            second.Start();
            listeners.Add(second);
        }
        catch (SocketException)
        {
            // no IPv6 here, the browser finds 127.0.0.1
        }
    }

    public int Port { get; }

    /// <summary>waits for the browser, a CloudProblem when Microsoft said no or nobody came</summary>
    public async Task<string> Code(TimeSpan wait, CancellationToken stop)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
        limit.CancelAfter(wait > TimeSpan.Zero ? wait : TimeSpan.FromMilliseconds(1));
        foreach (var listener in listeners)
        {
            _ = Accept(listener, limit.Token);
        }

        try
        {
            var answer = await answered.Task.WaitAsync(limit.Token);
            return answer.Code ?? throw new CloudProblem(answer.Problem ?? "Microsoft did not sign you in.");
        }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested)
        {
            throw new CloudProblem("Nobody signed in at Microsoft in time. Select Connect to try again.");
        }
    }

    public void Dispose()
    {
        foreach (var listener in listeners)
        {
            listener.Dispose();
        }
    }

    private async Task Accept(TcpListener listener, CancellationToken stop)
    {
        try
        {
            while (!stop.IsCancellationRequested)
            {
                var client = await listener.AcceptTcpClientAsync(stop);
                _ = Serve(client, stop);
            }
        }
        catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException or SocketException)
        {
            // closed, the sign-in came or its time ran out
        }
    }

    private async Task Serve(TcpClient client, CancellationToken stop)
    {
        try
        {
            using (client)
            {
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
                limit.CancelAfter(RequestTime);
                var stream = client.GetStream();
                if (await ReadHead(stream, limit.Token) is not { } head)
                {
                    return;
                }

                var reply = Read(head);
                try
                {
                    await Send(stream, reply, limit.Token);
                }
                finally
                {
                    // it still counts when the browser didn't wait for the page
                    if (reply.Answer is { } answer)
                    {
                        answered.TrySetResult(answer);
                    }
                }
            }
        }
        catch (Exception e) when (e is OperationCanceledException or IOException or SocketException or ObjectDisposedException)
        {
            // said nothing or went away, the next one may be the browser
        }
    }

    // only GET / on localhost with our state counts, anything else changes nothing
    private Reply Read(string head)
    {
        var lines = head.Split("\r\n");
        var host = lines.Skip(1).FirstOrDefault(line => line.StartsWith("Host:", StringComparison.OrdinalIgnoreCase))?[5..].Trim() ?? "";
        if (lines[0].Split(' ') is not ["GET", var target, _] || !IsThisComputer(host))
        {
            return new Reply(HttpStatusCode.BadRequest, "That is not a sign-in coming back.");
        }

        var cut = target.IndexOf('?');
        var path = cut < 0 ? target : target[..cut];
        if (path != "/")
        {
            return new Reply(HttpStatusCode.NotFound, "There is nothing here.");
        }

        var query = QueryHelpers.ParseQuery(cut < 0 ? "" : target[cut..]);
        string Value(string name) => query.TryGetValue(name, out var value) ? value.ToString() : "";
        if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Value("state")), state))
        {
            return new Reply(HttpStatusCode.BadRequest, "This is not the sign-in that is being waited for. Go back and select Connect again.");
        }

        if (Value("code") is { Length: > 0 } code)
        {
            return new Reply(
                HttpStatusCode.OK,
                "You are signed in. Microsoft cloud is being set up now, and you can close this window.",
                "Signed in",
                new Answer(code, null));
        }

        var problem = ProblemIn(Value("error"), Value("error_description"));
        return new Reply(
            HttpStatusCode.OK,
            $"{problem} Go back and select Connect to try again.",
            "The sign-in did not finish",
            new Answer(null, problem));
    }

    private static string ProblemIn(string error, string description)
    {
        if (error == "access_denied")
        {
            return "The sign-in was declined at Microsoft.";
        }

        var said = description.Split('\r', '\n')[0];
        if (said.Length == 0)
        {
            said = error.Length > 0 ? error : "it gave no reason";
        }

        return $"Microsoft refused the sign-in: {said}";
    }

    private bool IsThisComputer(string host) =>
        host.Equals($"localhost:{Port}", StringComparison.OrdinalIgnoreCase) || host == $"127.0.0.1:{Port}" || host == $"[::1]:{Port}";

    // null when it's too long or the browser hung up
    private static async Task<string?> ReadHead(NetworkStream stream, CancellationToken stop)
    {
        var bytes = new byte[MostBytes];
        var length = 0;
        while (length < MostBytes)
        {
            var read = await stream.ReadAsync(bytes.AsMemory(length), stop);
            if (read == 0)
            {
                return null;
            }

            length += read;
            var end = bytes.AsSpan(0, length).IndexOf("\r\n\r\n"u8);
            if (end >= 0)
            {
                return Encoding.ASCII.GetString(bytes, 0, end);
            }
        }

        return null;
    }

    private static async Task Send(NetworkStream stream, Reply reply, CancellationToken stop)
    {
        var nonce = Convert.ToHexString(RandomNumberGenerator.GetBytes(12));
        var page = Encoding.UTF8.GetBytes(Page(reply, nonce));
        string[] head =
        [
            $"HTTP/1.1 {(int) reply.Status} {ReasonPhrases.GetReasonPhrase((int) reply.Status)}",
            "Content-Type: text/html; charset=utf-8",
            $"Content-Length: {page.Length}",
            "Connection: close",
            "Cache-Control: no-store",
            "Referrer-Policy: no-referrer",
            "X-Content-Type-Options: nosniff",
            "X-Frame-Options: DENY",
            $"Content-Security-Policy: default-src 'none'; style-src 'nonce-{nonce}'; script-src 'nonce-{nonce}'; frame-ancestors 'none'",
        ];
        await stream.WriteAsync(Encoding.ASCII.GetBytes($"{string.Join("\r\n", head)}\r\n\r\n"), stop);
        await stream.WriteAsync(page, stop);
        await stream.FlushAsync(stop);
    }

    private static string Page(Reply reply, string nonce) =>
        $$"""
        <!doctype html>
        <html lang="en">
        <head>
        <meta charset="utf-8">
        <title>{{WebUtility.HtmlEncode(Product.Title)}}</title>
        <style nonce="{{nonce}}">
        html { height: 100% }
        body {
          display: grid;
          place-content: center;
          justify-items: center;
          gap: 8px;
          height: 100%;
          margin: 0;
          padding: 24px;
          box-sizing: border-box;
          background: #0B0C14;
          color: #E6E8F2;
          font: 15px/1.5 "Segoe UI", system-ui, sans-serif;
          text-align: center;
        }
        h1 { margin: 0; font-size: 22px; color: #F2F3FA }
        p { max-width: 420px; margin: 0; color: #8A8FA8 }
        </style>
        </head>
        <body>
        <h1>{{WebUtility.HtmlEncode(reply.Title ?? Product.Title)}}</h1>
        <p>{{WebUtility.HtmlEncode(reply.Text)}}</p>
        {{ScriptFor(reply, nonce)}}
        </body>
        </html>
        """;

    // takes the code out of the address bar and closes the window where the browser lets it
    private static string ScriptFor(Reply reply, string nonce)
    {
        if (reply.Answer is not { } answer)
        {
            return "";
        }

        var close = answer.Code is null ? "" : "setTimeout(function(){window.close()},1200);";
        return $"<script nonce=\"{nonce}\">history.replaceState(null,'','/');{close}</script>";
    }

    private sealed record Answer(string? Code, string? Problem);

    private sealed record Reply(HttpStatusCode Status, string Text, string? Title = null, Answer? Answer = null);
}
