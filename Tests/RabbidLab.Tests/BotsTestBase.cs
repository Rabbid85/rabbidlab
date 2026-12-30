using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

/// <summary>tests with a bot on a pretend platform</summary>
public abstract class BotsTestBase : AppTests, IAsyncLifetime
{
    protected HttpClient Admin { get; private set; } = null!;

    protected Bots Store => App.Services.GetRequiredService<Bots>();

    protected FakeBotLine Line => App.BotPlatform.Line;

    public async Task InitializeAsync() => Admin = await App.SignedIn();

    public Task DisposeAsync() => Task.CompletedTask;

    protected Task<string> AddBot(object? tell = null) => AddBotFrom(new { token = FakeBotPlatform.Good, server = "1", tell });

    protected async Task<string> AddBotFrom(object form)
    {
        var added = await Done("", form);
        return added.Text("id");
    }

    protected Task TurnOn(string id, string feature) => Done($"/{id}/feature", new { feature, on = true });

    protected Task TurnOff(string id, string feature) => Done($"/{id}/feature", new { feature, on = false });

    protected Task<JsonElement> Read(string path) => Admin.GetJson($"/api/bots{path}");

    protected async Task<JsonElement> Done(string path, object? body = null)
    {
        var answer = await Send(path, body);
        Assert.True(answer.IsSuccessStatusCode, await answer.Content.ReadAsStringAsync());

        return await answer.Json();
    }

    protected async Task Refused(string reason, string path, object? body = null)
    {
        var answer = await Send(path, body);
        Assert.Equal(HttpStatusCode.BadRequest, answer.StatusCode);

        Assert.Contains(reason, await answer.Error());
    }

    protected static Task Until(Func<bool> isSo) => Wait.Until(isSo);

    private Task<HttpResponseMessage> Send(string path, object? body) => body is null
        ? Admin.PostAsync($"/api/bots{path}", null)
        : Admin.PostAsJsonAsync($"/api/bots{path}", body);
}
