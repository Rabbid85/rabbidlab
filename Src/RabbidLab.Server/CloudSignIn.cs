using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.WebUtilities;

namespace RabbidLab.Server;

/// <summary>Where Microsoft's sign-in comes back to: a listener on this computer only, on a port of its own, open for one sign-in. The browser is sent to http://localhost with a code, and the code is taken only with the state this connect made.</summary>
public sealed class SignInReturn : IDisposable
{
    private const int Most = 16 * 1024;
    private readonly List<TcpListener> listeners = [];
    private readonly byte[] state;

    public int Port { get; }

    public SignInReturn(string state)
    {
        this.state = Encoding.ASCII.GetBytes(state);
        var four = new TcpListener(IPAddress.Loopback, 0);
        four.Start();
        Port = ((IPEndPoint) four.LocalEndpoint).Port;
        listeners.Add(four);
        try
        {
            var six = new TcpListener(IPAddress.IPv6Loopback, Port);
            six.Start();
            listeners.Add(six);
        }
        catch (SocketException)
        {
            // No IPv6 here, or the port is taken on it: the browser comes to 127.0.0.1.
        }
    }

    /// <summary>Waits for the browser to come back, answers it with a page to close, and gives the code. A CloudProblem when Microsoft sent an error or nobody came in time.</summary>
    public async Task<string> Code(TimeSpan wait, CancellationToken stop)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
        limit.CancelAfter(wait > TimeSpan.Zero ? wait : TimeSpan.FromMilliseconds(1));
        var answer = new TaskCompletionSource<(string? Code, string? Error)>(TaskCreationOptions.RunContinuationsAsynchronously);
        foreach (var listener in listeners)
        {
            _ = Accept(listener, answer, limit.Token);
        }
        try
        {
            var (code, error) = await answer.Task.WaitAsync(limit.Token);
            return code ?? throw new CloudProblem(error ?? "Microsoft did not sign you in.");
        }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested)
        {
            throw new CloudProblem("Nobody signed in at Microsoft in time. Select Connect to try again.");
        }
    }

    private async Task Accept(TcpListener listener, TaskCompletionSource<(string?, string?)> answer, CancellationToken stop)
    {
        try
        {
            while (!stop.IsCancellationRequested)
            {
                var client = await listener.AcceptTcpClientAsync(stop);
                _ = Serve(client, answer, stop);
            }
        }
        catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException or SocketException)
        {
            // Closed: the sign-in came, or its time ran out.
        }
    }

    // One request: only GET / on localhost with this connect's state counts. Anything else gets a short answer and changes nothing.
    private async Task Serve(TcpClient client, TaskCompletionSource<(string?, string?)> answer, CancellationToken stop)
    {
        try
        {
            using (client)
            {
                using var hurry = CancellationTokenSource.CreateLinkedTokenSource(stop);
                hurry.CancelAfter(TimeSpan.FromSeconds(5));
                var stream = client.GetStream();
                if (await Head(stream, hurry.Token) is not { } head)
                {
                    return;
                }
                var lines = head.Split("\r\n");
                var first = lines[0].Split(' ');
                var host = lines.Skip(1).FirstOrDefault(l => l.StartsWith("Host:", StringComparison.OrdinalIgnoreCase))?[5..].Trim() ?? "";
                if (first.Length != 3 || first[0] != "GET" || !Local(host))
                {
                    await Say(stream, 400, "Bad Request", "That is not a sign-in coming back.", null, hurry.Token);
                    return;
                }
                var cut = first[1].IndexOf('?');
                if ((cut < 0 ? first[1] : first[1][..cut]) != "/")
                {
                    await Say(stream, 404, "Not Found", "There is nothing here.", null, hurry.Token);
                    return;
                }
                var query = QueryHelpers.ParseQuery(cut < 0 ? "" : first[1][cut..]);
                if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(query.TryGetValue("state", out var s) ? s.ToString() : ""), state))
                {
                    await Say(stream, 400, "Bad Request", "This is not the sign-in that is being waited for. Go back and select Connect again.", null, hurry.Token);
                    return;
                }
                if (query.TryGetValue("code", out var code) && code.ToString().Length > 0)
                {
                    try
                    {
                        await Say(stream, 200, "OK", "You are signed in. Microsoft cloud is being set up now, and you can close this window.", "Signed in", hurry.Token);
                    }
                    finally
                    {
                        answer.TrySetResult((code.ToString(), null));
                    }
                    return;
                }
                var error = query.TryGetValue("error", out var e) ? e.ToString() : "";
                var said = query.TryGetValue("error_description", out var d) ? d.ToString().Split('\r', '\n')[0] : error;
                var problem = error == "access_denied" ? "The sign-in was declined at Microsoft." : $"Microsoft refused the sign-in: {(said.Length > 0 ? said : "it gave no reason")}";
                try
                {
                    await Say(stream, 200, "OK", $"{problem} Go back and select Connect to try again.", "The sign-in did not finish", hurry.Token);
                }
                finally
                {
                    answer.TrySetResult((null, problem));
                }
            }
        }
        catch (Exception e) when (e is OperationCanceledException or IOException or SocketException or ObjectDisposedException)
        {
            // A connection that sent nothing, or went away: the next one may be the browser.
        }
    }

    private bool Local(string host) =>
        host.Equals($"localhost:{Port}", StringComparison.OrdinalIgnoreCase) || host == $"127.0.0.1:{Port}" || host == $"[::1]:{Port}";

    // The request's first line and headers. Null when it is too long, or the connection closed first.
    private static async Task<string?> Head(NetworkStream stream, CancellationToken stop)
    {
        var bytes = new byte[Most];
        var have = 0;
        while (have < Most)
        {
            var read = await stream.ReadAsync(bytes.AsMemory(have, Most - have), stop);
            if (read == 0)
            {
                return null;
            }
            have += read;
            var text = Encoding.ASCII.GetString(bytes, 0, have);
            var end = text.IndexOf("\r\n\r\n", StringComparison.Ordinal);
            if (end >= 0)
            {
                return text[..end];
            }
        }
        return null;
    }

    // A small page of its own. On a sign-in it takes the code out of the address bar and closes itself where the browser allows.
    private static async Task Say(NetworkStream stream, int code, string reason, string text, string? title, CancellationToken stop)
    {
        var nonce = Convert.ToHexString(RandomNumberGenerator.GetBytes(12));
        var page = $"<!doctype html><html lang=\"en\"><head><meta charset=\"utf-8\"><title>{WebUtility.HtmlEncode(Product.Title)}</title>"
            + $"<style nonce=\"{nonce}\">html{{height:100%}}body{{display:grid;place-content:center;justify-items:center;gap:8px;height:100%;margin:0;padding:24px;box-sizing:border-box;background:#0B0C14;color:#E6E8F2;font:15px/1.5 \"Segoe UI\",system-ui,sans-serif;text-align:center}}"
            + "h1{margin:0;font-size:22px;color:#F2F3FA}p{max-width:420px;margin:0;color:#8A8FA8}</style></head>"
            + $"<body><h1>{WebUtility.HtmlEncode(title ?? Product.Title)}</h1><p>{WebUtility.HtmlEncode(text)}</p>"
            + (title is null ? "" : $"<script nonce=\"{nonce}\">history.replaceState(null,'','/');{(code == 200 && title == "Signed in" ? "setTimeout(function(){window.close()},1200);" : "")}</script>")
            + "</body></html>";
        var body = Encoding.UTF8.GetBytes(page);
        var head = $"HTTP/1.1 {code} {reason}\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {body.Length}\r\nConnection: close\r\nCache-Control: no-store\r\nReferrer-Policy: no-referrer\r\n"
            + $"X-Content-Type-Options: nosniff\r\nX-Frame-Options: DENY\r\nContent-Security-Policy: default-src 'none'; style-src 'nonce-{nonce}'; script-src 'nonce-{nonce}'; frame-ancestors 'none'\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(head), stop);
        await stream.WriteAsync(body, stop);
        await stream.FlushAsync(stop);
    }

    public void Dispose()
    {
        foreach (var listener in listeners)
        {
            listener.Dispose();
        }
    }
}
