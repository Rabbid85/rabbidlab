using System.Net;
using System.Net.Sockets;
using System.Text;

namespace RabbidLab.Tests;

/// <summary>a web site on loopback with these pages, everything else is a 404</summary>
internal sealed class FakeSite : IDisposable
{
    private readonly Dictionary<string, (string Type, byte[] Body)> pages;
    private readonly TcpListener listener;
    private readonly CancellationTokenSource stop = new();

    public FakeSite(Dictionary<string, (string Type, byte[] Body)> pages, string at = "127.0.0.1")
    {
        this.pages = pages;
        listener = new TcpListener(IPAddress.Parse(at), 0);
        listener.Start();
        Port = ((IPEndPoint) listener.LocalEndpoint).Port;
        _ = Task.Run(Serve);
    }

    public int Port { get; }

    public void Dispose()
    {
        stop.Cancel();
        listener.Stop();
    }

    private async Task Serve()
    {
        while (!stop.IsCancellationRequested)
        {
            using var client = await listener.AcceptTcpClientAsync(stop.Token);
            var stream = client.GetStream();
            var path = await ReadPath(stream);
            var page = PageAt(path);
            var (type, body) = page ?? ("text/plain", "no"u8.ToArray());
            var head = $"HTTP/1.1 {(page is null ? "404 Not Found" : "200 OK")}\r\n"
                + $"Content-Type: {type}\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n";
            await stream.WriteAsync(Encoding.ASCII.GetBytes(head));
            await stream.WriteAsync(body);
        }
    }

    private static async Task<string> ReadPath(NetworkStream stream)
    {
        var request = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
        var path = (await request.ReadLineAsync())?.Split(' ').ElementAtOrDefault(1) ?? "/";
        while (!string.IsNullOrEmpty(await request.ReadLineAsync()))
        {
            // the headers have to be read before the answer goes out
        }

        return path;
    }

    // a page with a query in its address also answers a longer one that starts the same
    private (string Type, byte[] Body)? PageAt(string path)
    {
        var key = pages.ContainsKey(path)
            ? path
            : pages.Keys.FirstOrDefault(page => page.Contains('?') && path.StartsWith(page, StringComparison.Ordinal));
        return key is null ? null : pages[key];
    }
}
