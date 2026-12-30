using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed class AppConnectorTests : AppTests
{
    private static readonly CancellationToken None = CancellationToken.None;
    private readonly FakeAppWeb web = new();
    private readonly AppLink desk = new(new Dictionary<string, string> { ["url"] = FakeAppWeb.Scim }, "scim token");

    private ScimConnector Scim => new(new AppHttp(web));

    private GoogleConnector Google => new(new AppHttp(web), App.Clock);

    public override void Dispose()
    {
        web.Dispose();
        base.Dispose();
    }

    private static AppLink GoogleLink(string key)
    {
        var secret = new JsonObject { ["client_email"] = "sync@contoso.com", ["private_key"] = key }.ToJsonString();
        return new AppLink(new Dictionary<string, string> { ["domain"] = "contoso.com", ["admin"] = "boss@contoso.com" }, secret);
    }

    private (ScriptConnector Connector, AppLink Link) Scripts(string name, string text)
    {
        var folder = Directory.CreateDirectory(Path.Combine(Data, "Connectors", "Erp")).FullName;
        File.WriteAllText(Path.Combine(folder, "Read.ps1"), "'{}'");
        File.WriteAllText(Path.Combine(folder, name), text, new UTF8Encoding(true));
        var link = new AppLink(new Dictionary<string, string> { ["folder"] = "Erp" }, "erp secret");
        return (new ScriptConnector(App.Services.GetRequiredService<DataFolder>()), link);
    }

    [Fact]
    public async Task Everyone_is_read_from_an_app_that_sends_fewer_than_asked_for()
    {
        web.MostPerPage = 30;
        for (var number = 0; number < 95; number++)
        {
            web.Users.Add(FakeAppWeb.ScimUser($"u{number}", $"user{number}", $"User {number}"));
        }

        var read = await Scim.Read(desk, None);

        Assert.Equal(95, read.Accounts.Count);
        Assert.Equal(95, read.Accounts.Select(account => account.Id).Distinct().Count());
    }

    [Fact]
    public async Task What_an_app_sends_that_makes_no_sense_is_left_out()
    {
        web.Instead = (_, url) => FakeAppWeb.Json(url.Contains("Users", StringComparison.Ordinal)
            ? """{"totalResults":"3","Resources":[{"id":7,"userName":"pat","emails":"none","active":"yes"},{"userName":"no id"},"text"]}"""
            : """{"totalResults":1,"Resources":[{"id":"g1","displayName":null,"members":{"value":"7"}}]}""");

        var read = await Scim.Read(desk, None);

        var account = Assert.Single(read.Accounts);
        Assert.Equal(("7", "pat", "", true), (account.Id, account.Name, account.Email, account.Active));
        Assert.Equal("g1", Assert.Single(read.Groups).Name);
    }

    [Fact]
    public async Task An_app_that_spells_its_charset_wrong_can_still_be_read()
    {
        web.Instead = (_, _) =>
        {
            var answer = FakeAppWeb.Json("""{"totalResults":1,"Resources":[{"id":"1","displayName":"José Núñez"}]}""");
            answer.Content.Headers.Remove("Content-Type");
            answer.Content.Headers.TryAddWithoutValidation("Content-Type", "application/json; charset=utf8");
            return answer;
        };

        var read = await Scim.Read(desk, None);

        Assert.Equal("José Núñez", read.Accounts[0].Name);
    }

    [Theory]
    [InlineData("{\"detail\":\"Wrong token\"}", "helpdesk.contoso.com answered 403: Wrong token")]
    [InlineData("<html>", "helpdesk.contoso.com answered 403")]
    [InlineData("[1]", "helpdesk.contoso.com answered 403")]
    public async Task A_refusal_says_what_the_app_said(string answer, string expected)
    {
        web.Instead = (_, _) => FakeAppWeb.Json(answer, HttpStatusCode.Forbidden);

        var problem = await Assert.ThrowsAsync<AppProblem>(() => Scim.Read(desk, None));

        Assert.Equal(expected, problem.Message);
    }

    [Fact]
    public async Task Google_groups_come_in_order_with_their_own_members()
    {
        using var rsa = RSA.Create(2048);
        for (var number = 0; number < 20; number++)
        {
            web.GoogleGroups.Add(new JsonObject { ["id"] = $"g{number}", ["email"] = $"group{number}@contoso.com" });
            web.GoogleMembers[$"g{number}"] = [$"m{number}"];
        }

        var read = await Google.Read(GoogleLink(rsa.ExportPkcs8PrivateKeyPem()), None);

        Assert.Equal(
            Enumerable.Range(0, 20).Select(number => $"g{number} m{number}"),
            read.Groups.Select(group => $"{group.Id} {group.Members.Single()}"));
        Assert.Single(web.Sent, line => line.EndsWith("/token", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("-----BEGIN PRIVATE KEY-----\nMIIEvQIBADANBgkq\n-----END PRIVATE KEY-----")]
    [InlineData("no key at all")]
    public async Task A_damaged_google_key_says_so(string key)
    {
        var problem = await Assert.ThrowsAsync<AppProblem>(() => Google.Read(GoogleLink(key), None));

        Assert.Equal("The private key in the service account key could not be read.", problem.Message);
    }

    [Fact]
    public async Task Scripts_get_names_as_they_are_and_the_last_line_is_the_new_id()
    {
        var (connector, link) = Scripts(
            "New-Account.ps1",
            "param($Username, $Name, $Email, $First, $Last)\n\"making it\"\n\"$Name $env:RABBIDLAB_SECRET\"");

        var id = await connector.Create(link, new AppPerson("jose", "José $(Get-Date) \"Núñez\"", "", "José", "Núñez"), None);

        Assert.Equal("José $(Get-Date) \"Núñez\" erp secret", id);
    }

    [Theory]
    [InlineData("'{ \"accounts\": { \"id\": \"7\" } }'")]
    [InlineData("'{ \"groups\": [ { \"id\": \"r1\", \"members\": \"7\" } ] }'")]
    [InlineData("'[]'")]
    [InlineData("'nothing'")]
    public async Task A_script_that_prints_something_else_is_a_problem_and_not_an_empty_app(string text)
    {
        var (connector, link) = Scripts("Read.ps1", text);

        var problem = await Assert.ThrowsAsync<AppProblem>(() => connector.Read(link, None));

        Assert.StartsWith("Read.ps1 did not print the JSON expected", problem.Message);
    }

    [Fact]
    public async Task A_script_ends_when_the_server_stops()
    {
        var (connector, link) = Scripts("Read.ps1", "$PID | Set-Content \"$PSScriptRoot\\running.txt\"\nStart-Sleep 60");
        var running = Path.Combine(Data, "Connectors", "Erp", "running.txt");
        using var server = new CancellationTokenSource();

        var reading = connector.Read(link, server.Token);
        await Wait.Until(() => File.Exists(running) && new FileInfo(running).Length > 0, "the script to start");

        await server.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reading);

        var id = int.Parse(File.ReadAllText(running), null);
        await Wait.Until(() => Process.GetProcesses().All(process => process.Id != id), "the script to end");
    }
}
