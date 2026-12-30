using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

/// <summary>computers with the client on them</summary>
internal static class TestClients
{
    /// <summary>a computer that joins, and its client</summary>
    public static async Task<(string Id, HttpClient Client)> Join(
        this TestApp app,
        string computer = "SHOP-PC",
        string os = "Windows 11 Pro",
        string version = "1.1.650")
    {
        var (id, secret) = await app.JoinWithSecret(computer, os, version);
        return (id, app.ClientOf(id, secret));
    }

    /// <summary>a computer that joins, for tests that make its client themselves</summary>
    public static async Task<(string Id, string Secret)> JoinWithSecret(
        this TestApp app,
        string computer = "SHOP-PC",
        string os = "Windows 11 Pro",
        string version = "1.1.650")
    {
        var joined = await app.CreateClient().PostAsJsonAsync("/api/clients/join", new { computer, os, version }).Json();
        return (joined.Text("id"), joined.Text("secret"));
    }

    /// <summary>the client that joined with this id and secret</summary>
    public static HttpClient ClientOf(this TestApp app, string id, string secret) => app.CreateClient().AsComputer(id, secret);

    public static HttpClient AsComputer(this HttpClient client, string id, string secret)
    {
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("RabbidLab-Client", $"{id}:{secret}");
        return client;
    }

    public static async Task Approve(this HttpClient admin, string id) =>
        await admin.PostAsync($"/api/clients/{id}/approve", null).Ok();

    /// <summary>the jobs waiting for this computer, it has them from now on</summary>
    public static async Task<List<JsonElement>> TakeJobs(this HttpClient client) =>
        (await client.PostAsync("/api/clients/jobs/take", null).Json()).Items("jobs");

    /// <summary>every step of a job ended like this</summary>
    public static Task<HttpResponseMessage> ReportJob(this HttpClient client, JsonElement job, int exit = 0, string? output = null)
    {
        output ??= exit == 0 ? "Done." : "It failed.";
        var steps = job.Items("steps").Select(_ => new { exit, output, seconds = 1 });
        return client.PostAsJsonAsync("/api/clients/jobs/done", new { id = job.Text("id"), steps });
    }

    /// <summary>true while the server holds this computer's question what to do next</summary>
    public static bool IsListening(this TestApp app, string id) =>
        app.Services.GetRequiredService<ClientCommands>().Listening(id);

    /// <summary>asks for what to do next and waits until the server holds the question</summary>
    public static async Task<Task<HttpResponseMessage>> Listen(
        this TestApp app,
        string id,
        HttpClient client,
        CancellationToken stop = default)
    {
        var next = client.PostAsync("/api/clients/next", null, stop);
        await Wait.Until(() => app.IsListening(id) || next.IsCompleted, "the client to listen");
        return next;
    }

    /// <summary>listens, and answers the one order it gets like this</summary>
    public static async Task<Task<JsonElement>> Answer(
        this TestApp app,
        string id,
        HttpClient client,
        Func<JsonElement, object> answer)
    {
        var orders = await app.Answer(id, client, 1, answer);
        return First();

        async Task<JsonElement> First() => (await orders)[0];
    }

    /// <summary>the same for as many orders as it will get</summary>
    public static async Task<Task<List<JsonElement>>> Answer(
        this TestApp app,
        string id,
        HttpClient client,
        int count,
        Func<JsonElement, object> answer)
    {
        var next = await app.Listen(id, client);
        return AnswerAll();

        async Task<List<JsonElement>> AnswerAll()
        {
            var orders = new List<JsonElement>();
            while (true)
            {
                var order = await next.Json();
                orders.Add(order);
                if (orders.Count < count)
                {
                    // before the answer, so the next order finds it listening
                    next = client.PostAsync("/api/clients/next", null);
                }

                await client.PostAsJsonAsync("/api/clients/done", answer(order)).Ok();
                if (orders.Count == count)
                {
                    return orders;
                }
            }
        }
    }
}
