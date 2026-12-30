using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace RabbidLab.Server;

/// <summary>TrueNAS said no, in its own words</summary>
public sealed class TrueNasFault(string message) : Exception(message);

/// <summary>asks TrueNAS for things, over its websocket or over REST on the versions from before that</summary>
public abstract class TrueNasApi : IAsyncDisposable
{
    /// <summary>signed in, or null when it refused the key</summary>
    public static async Task<TrueNasApi?> SignIn(DeviceHttp device, string root, string key, CancellationToken stop)
    {
        var address = $"ws{root["http".Length..]}/api/current";
        if (await device.OpenSocket(address, stop) is not { } socket)
        {
            device.Http.DefaultRequestHeaders.Authorization = new("Bearer", key);
            return new TrueNasRest(device, $"{root}/api/v2.0");
        }

        var api = new TrueNasSocket(socket);
        try
        {
            if ((await api.Call("auth.login_with_api_key", [key], stop)).ValueKind == JsonValueKind.True)
            {
                return api;
            }
        }
        catch (TrueNasFault)
        {
            // an expired or revoked key ends up here
        }
        await api.DisposeAsync();
        return null;
    }

    public abstract Task<JsonElement> Call(string method, object[] parameters, CancellationToken stop);

    /// <summary>first message of something it keeps sending, empty when it doesn't</summary>
    public abstract Task<JsonElement> Live(string name, CancellationToken stop);

    /// <summary>empty when this version doesn't have it or the key can't read it</summary>
    public async Task<JsonElement> Ask(string method, CancellationToken stop, params object[] parameters)
    {
        try
        {
            return await Call(method, parameters, stop);
        }
        catch (Exception e) when (e is TrueNasFault or HttpRequestException or JsonException)
        {
            return default;
        }
    }

    public abstract ValueTask DisposeAsync();
}

/// <summary>JSON-RPC over a websocket, from 25.04 on</summary>
internal sealed class TrueNasSocket : TrueNasApi
{
    private const string LiveUpdate = "collection_update";
    private static readonly TimeSpan LiveWait = TimeSpan.FromSeconds(6);

    private readonly WebSocket socket;
    private readonly CancellationTokenSource closing = new();
    private readonly SemaphoreSlim sending = new(1);
    private readonly ConcurrentDictionary<int, TaskCompletionSource<JsonElement>> calls = [];
    private readonly ConcurrentDictionary<string, TaskCompletionSource<JsonElement>> live = [];
    private readonly Task reading;
    private int lastId;

    public TrueNasSocket(WebSocket socket)
    {
        this.socket = socket;
        reading = Task.Run(ReadAll);
    }

    public override async Task<JsonElement> Call(string method, object[] parameters, CancellationToken stop)
    {
        var id = Interlocked.Increment(ref lastId);
        var answer = Waiter();
        calls[id] = answer;
        if (reading.IsCompleted)
        {
            throw new IOException("The connection was closed");
        }

        var request = new { jsonrpc = "2.0", id, method, @params = parameters };
        var bytes = JsonSerializer.SerializeToUtf8Bytes(request);
        await sending.WaitAsync(stop);
        try
        {
            await socket.SendAsync(bytes, WebSocketMessageType.Text, endOfMessage: true, stop);
        }
        finally
        {
            sending.Release();
        }
        return await answer.Task.WaitAsync(stop);
    }

    public override async Task<JsonElement> Live(string name, CancellationToken stop)
    {
        var message = Waiter();
        live[name] = message;
        try
        {
            await Call("core.subscribe", [name], stop);
            return await message.Task.WaitAsync(LiveWait, stop);
        }
        catch (Exception e) when (e is TrueNasFault or TimeoutException)
        {
            return default;
        }
    }

    private static TaskCompletionSource<JsonElement> Waiter() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private async Task ReadAll()
    {
        Exception ended = new IOException("The connection was closed");
        try
        {
            while (await ReadOne() is { } message)
            {
                Deliver(message);
            }
        }
        catch (Exception e) when (e is WebSocketException or OperationCanceledException or JsonException)
        {
            ended = e is JsonException ? e : ended;
        }

        foreach (var waiter in calls.Values.Concat(live.Values))
        {
            waiter.TrySetException(ended);
            // nobody may be waiting for it any more
            _ = waiter.Task.Exception;
        }
    }

    private async Task<JsonElement?> ReadOne()
    {
        var buffer = new byte[16 * 1024];
        using var text = new MemoryStream();
        while (true)
        {
            var part = await socket.ReceiveAsync(buffer, closing.Token);
            if (part.MessageType == WebSocketMessageType.Close)
            {
                return null;
            }
            text.Write(buffer, 0, part.Count);
            if (part.EndOfMessage)
            {
                return JsonSerializer.Deserialize<JsonElement>(text.ToArray());
            }
        }
    }

    private void Deliver(JsonElement message)
    {
        if (message.Text("method") == LiveUpdate)
        {
            if (live.TryGetValue(message.Text("params", "collection") ?? "", out var subscriber))
            {
                subscriber.TrySetResult(message.At("params", "fields") ?? default);
            }
            return;
        }
        if (message.Number("id") is not { } id || !calls.TryRemove((int) id, out var call))
        {
            return;
        }

        if (message.At("error") is { ValueKind: JsonValueKind.Object } error)
        {
            call.TrySetException(new TrueNasFault(error.Text("data", "reason") ?? error.Text("message") ?? "an error"));
            return;
        }
        call.TrySetResult(message.At("result") ?? default);
    }

    public override async ValueTask DisposeAsync()
    {
        await closing.CancelAsync();
        socket.Abort();
        await reading;
        socket.Dispose();
        closing.Dispose();
        sending.Dispose();
    }
}

/// <summary>older versions, they have most of it but no live numbers</summary>
internal sealed class TrueNasRest(DeviceHttp device, string root) : TrueNasApi
{
    private static readonly Dictionary<string, string> Paths = new()
    {
        ["system.info"] = "system/info",
        ["pool.query"] = "pool",
        ["boot.get_state"] = "boot/get_state",
        ["disk.query"] = "disk",
        ["vm.query"] = "vm",
        ["app.query"] = "app",
        ["pool.snapshottask.query"] = "pool/snapshottask",
        ["replication.query"] = "replication",
    };

    public override Task<JsonElement> Call(string method, object[] parameters, CancellationToken stop) =>
        Paths.TryGetValue(method, out var path)
            ? device.Get($"{root}/{path}", stop)
            : Task.FromException<JsonElement>(new TrueNasFault("Not over REST"));

    public override Task<JsonElement> Live(string name, CancellationToken stop) => Task.FromResult<JsonElement>(default);

    public override ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
