using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;
using Xunit;

namespace RabbidLab.Tests;

/// <summary>Rabbid Lab with a pretend Discord, Slack and Teams, and an admin signed in</summary>
public abstract class BotsTestBase : IAsyncLifetime
{
    protected BotsTestBase()
    {
        Directory.CreateDirectory(Data);
        App = new TestApp(Data);
    }

    protected string Data { get; } = Path.Combine(Path.GetTempPath(), "rabbidlab-tests-" + Guid.NewGuid().ToString("N"));

    protected TestApp App { get; }

    protected HttpClient Admin { get; private set; } = null!;

    protected Bots Store => App.Services.GetRequiredService<Bots>();

    /// <summary>the connection opened last</summary>
    protected FakeBotLine Line => App.BotPlatform.Line;

    public async Task InitializeAsync() => Admin = await App.SignedIn();

    public Task DisposeAsync()
    {
        App.Dispose();
        try
        {
            Directory.Delete(Data, recursive: true);
        }
        catch (IOException)
        {
            // still in use, the temp folder gets cleaned anyway
        }

        return Task.CompletedTask;
    }

    /// <summary>add a Discord bot that posts these events, and return its id</summary>
    protected Task<string> AddBot(object? tell = null) => AddBotFrom(new { token = FakeBotPlatform.Good, server = "1", tell });

    protected async Task<string> AddBotFrom(object form)
    {
        var added = await Done("", form);
        return added.GetProperty("id").GetString()!;
    }

    protected Task TurnOn(string id, string feature) => Done($"/{id}/feature", new { feature, on = true });

    protected Task TurnOff(string id, string feature) => Done($"/{id}/feature", new { feature, on = false });

    protected Task<JsonElement> Read(string path) => Admin.GetFromJsonAsync<JsonElement>($"/api/bots{path}");

    /// <summary>a change that has to work, with what the server answered</summary>
    protected async Task<JsonElement> Done(string path, object? body = null)
    {
        var answer = await Send(path, body);
        Assert.True(answer.IsSuccessStatusCode, await answer.Content.ReadAsStringAsync());
        return await answer.Content.ReadFromJsonAsync<JsonElement>();
    }

    /// <summary>a change that has to be refused, with these words in the reason</summary>
    protected async Task Refused(string reason, string path, object? body = null)
    {
        var answer = await Send(path, body);
        Assert.Equal(HttpStatusCode.BadRequest, answer.StatusCode);

        var said = await answer.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Contains(reason, said.GetProperty("error").GetString());
    }

    protected static async Task Until(Func<bool> isSo)
    {
        for (var i = 0; i < 250 && !isSo(); i++)
        {
            await Task.Delay(20);
        }

        Assert.True(isSo());
    }

    private Task<HttpResponseMessage> Send(string path, object? body) => body is null
        ? Admin.PostAsync($"/api/bots{path}", null)
        : Admin.PostAsJsonAsync($"/api/bots{path}", body);
}
