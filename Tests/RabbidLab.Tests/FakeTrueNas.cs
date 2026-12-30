using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace RabbidLab.Tests;

/// <summary>a TrueNAS 25.10 that knows the methods a Storage sensor asks for, the way its API docs describe them</summary>
internal sealed class FakeTrueNas : IAsyncDisposable
{
    public const string Key = "1-abc";

    private readonly WebApplication app;

    public FakeTrueNas(Dictionary<string, string> answers, Dictionary<string, string> live)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        app = builder.Build();
        app.UseWebSockets();
        app.Map("/api/current", async (HttpContext context) =>
        {
            using var socket = await context.WebSockets.AcceptWebSocketAsync();
            while (await Read(socket, context.RequestAborted) is { } call)
            {
                Calls.Add(call.GetProperty("method").GetString()!);
                foreach (var message in Answer(call, answers, live))
                {
                    var bytes = Encoding.UTF8.GetBytes(message);
                    await socket.SendAsync(bytes, WebSocketMessageType.Text, true, context.RequestAborted);
                }
            }
        });
        app.StartAsync().GetAwaiter().GetResult();
    }

    public string Address => app.Urls.Single();

    public List<string> Calls { get; } = [];

    private static async Task<JsonElement?> Read(WebSocket socket, CancellationToken stop)
    {
        var buffer = new byte[64 * 1024];
        try
        {
            var part = await socket.ReceiveAsync(buffer, stop);
            return part.MessageType == WebSocketMessageType.Close ? null : JsonSerializer.Deserialize<JsonElement>(buffer.AsSpan(0, part.Count));
        }
        catch (Exception e) when (e is WebSocketException or OperationCanceledException)
        {
            return null;
        }
    }

    private static IEnumerable<string> Answer(JsonElement call, Dictionary<string, string> answers, Dictionary<string, string> live)
    {
        var id = call.GetProperty("id").GetInt32();
        var method = call.GetProperty("method").GetString()!;
        var parameters = call.GetProperty("params");
        if (method == "auth.login_with_api_key")
        {
            yield return Result(id, parameters[0].GetString() == Key ? "true" : "false");
        }
        else if (method == "core.subscribe")
        {
            yield return Result(id, "\"subscribed\"");
            var name = parameters[0].GetString()!;
            if (live.TryGetValue(name, out var fields))
            {
                yield return $$$"""{"jsonrpc":"2.0","method":"collection_update","params":{"msg":"added","collection":"{{{name}}}","fields":{{{fields}}}}}""";
            }
        }
        else if (answers.TryGetValue(method, out var answer))
        {
            yield return Result(id, answer);
        }
        else
        {
            yield return """{"jsonrpc":"2.0","id":ID,"error":{"code":-32001,"message":"Method call error","data":{"error":13,"reason":"Not authorized"}}}""".Replace("ID", $"{id}");
        }
    }

    private static string Result(int id, string json) => "{\"jsonrpc\":\"2.0\",\"id\":" + id + ",\"result\":" + json + "}";

    public async ValueTask DisposeAsync() => await app.DisposeAsync();
}
