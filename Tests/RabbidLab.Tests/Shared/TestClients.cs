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
        var joined = await app.CreateClient().PostAsJsonAsync("/api/clients/join", new { computer, os, version }).Json();
        var id = joined.Text("id");
        return (id, app.ClientOf(id, joined.Text("secret")));
    }

    /// <summary>the client that joined with this id and secret</summary>
    public static HttpClient ClientOf(this TestApp app, string id, string secret)
    {
        var client = app.CreateClient();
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

    /// <summary>asks for what to do next and waits until the server holds the question</summary>
    public static async Task<Task<HttpResponseMessage>> Listen(this TestApp app, string id, HttpClient client)
    {
        var next = client.PostAsync("/api/clients/next", null);
        var commands = app.Services.GetRequiredService<ClientCommands>();
        await Wait.Until(() => commands.Listening(id) || next.IsCompleted);
        return next;
    }

    /// <summary>listens, and answers the one order it gets like this</summary>
    public static async Task<Task<JsonElement>> Answer(
        this TestApp app,
        string id,
        HttpClient client,
        Func<JsonElement, object> answer)
    {
        var next = await app.Listen(id, client);
        return AnswerOnce();

        async Task<JsonElement> AnswerOnce()
        {
            var order = await next.Json();
            await client.PostAsJsonAsync("/api/clients/done", answer(order)).Ok();
            return order;
        }
    }
}
