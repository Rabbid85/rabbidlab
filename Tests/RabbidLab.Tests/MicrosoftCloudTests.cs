using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed class MicrosoftCloudTests : AppTests
{
    public MicrosoftCloudTests()
    {
        App.From = IPAddress.Loopback; // a browser on the server itself, where Microsoft's sign-in can come back
        App.Services.GetRequiredService<MicrosoftCloud>().Settle = TimeSpan.FromMilliseconds(10);
    }

    private static async Task<JsonNode> Json(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, text);

        return JsonNode.Parse(text)!;
    }

    // What the browser does after Connect: Microsoft's sign-in sends it back to this computer with a code (or with an error), and the state the connect made.
    private static async Task<HttpResponseMessage> Back(string url, string? code = "good-code", string? state = null, string? host = null)
    {
        var asked = QueryHelpers.ParseQuery(new Uri(url).Query);
        var back = $"{asked["redirect_uri"]}/?{(code is null ? "error=access_denied&error_description=AADSTS65004%3A+User+declined+to+consent" : $"code={code}")}&state={Uri.EscapeDataString(state ?? asked["state"].ToString())}";
        using var browser = new HttpClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, back);
        if (host is not null)
        {
            request.Headers.Host = host;
        }

        return await browser.SendAsync(request);
    }

    private async Task<JsonNode> Finished(HttpClient admin)
    {
        for (var i = 0; i < 400; i++)
        {
            var now = await Json(await admin.GetAsync("/api/cloud"));
            if (now["connecting"]?["finished"]?.GetValue<bool>() == true)
            {
                return now;
            }

            await Task.Delay(20);
        }

        throw new TimeoutException("Connecting Microsoft cloud never finished.");
    }

    // Connect, sign in at the pretend Microsoft, come back with the code, and wait for the server to finish setting up.
    private async Task<HttpClient> Connected()
    {
        var admin = await App.SignedIn();
        var started = await Json(await admin.PostAsJsonAsync("/api/cloud/connect", new { }));
        var waiting = await Json(await admin.GetAsync("/api/cloud"));
        Assert.False(waiting["connected"]!.GetValue<bool>());
        Assert.Equal("Waiting for you to sign in at Microsoft", waiting["connecting"]!["step"]!.GetValue<string>());
        Assert.Equal(0, waiting["connecting"]!["at"]!.GetValue<int>());
        Assert.Equal(started["url"]!.GetValue<string>(), waiting["connecting"]!["url"]!.GetValue<string>());

        var page = await Back(started["url"]!.GetValue<string>());
        Assert.Contains("You are signed in", await page.Content.ReadAsStringAsync());

        var now = await Finished(admin);
        Assert.Null(now["connecting"]?["problem"]?.GetValue<string>());
        Assert.True(now["connected"]!.GetValue<bool>());

        // Every step was counted, and the count is the one the page is told.
        Assert.Equal(now["connecting"]!["of"]!.GetValue<int>(), now["connecting"]!["at"]!.GetValue<int>());

        return admin;
    }

    [Fact]
    public async Task Connect_signs_in_in_the_browser_with_a_code_that_only_this_connect_can_trade()
    {
        var admin = await App.SignedIn();
        var url = (await Json(await admin.PostAsJsonAsync("/api/cloud/connect", new { })))["url"]!.GetValue<string>();

        // Microsoft's own sign-in page, authorization code with PKCE, back to this computer and nowhere else.
        Assert.StartsWith("https://login.microsoftonline.com/organizations/oauth2/v2.0/authorize?", url);

        var asked = QueryHelpers.ParseQuery(new Uri(url).Query);
        Assert.Equal(MicrosoftCloud.SignInClient, asked["client_id"].ToString());
        Assert.Equal("code", asked["response_type"].ToString());
        Assert.Equal("S256", asked["code_challenge_method"].ToString());
        Assert.Equal("select_account", asked["prompt"].ToString());
        Assert.Matches("^http://localhost:[0-9]+$", asked["redirect_uri"].ToString());
        Assert.True(asked["state"].ToString().Length >= 32);

        // Asking again while it waits gives the same sign-in, not a second listener.
        Assert.Equal(url, (await Json(await admin.PostAsJsonAsync("/api/cloud/connect", new { })))["url"]!.GetValue<string>());

        await Back(url);
        Assert.True((await Finished(admin))["connected"]!.GetValue<bool>());

        // The code was traded with the secret half of the challenge, as a public client: no password, no secret, and never a device code.
        var trade = App.Microsoft.Sent("POST", "/organizations/oauth2/v2.0/token").Single(
            b => b.Contains("grant_type=authorization_code", StringComparison.Ordinal));
        var sent = QueryHelpers.ParseQuery(trade);
        Assert.Equal("good-code", sent["code"].ToString());
        Assert.Equal(asked["redirect_uri"].ToString(), sent["redirect_uri"].ToString());

        var challenge = Convert.ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes(sent["code_verifier"].ToString())))
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
        Assert.Equal(asked["code_challenge"].ToString(), challenge);
        Assert.DoesNotContain("client_secret", trade);
        Assert.Empty(App.Microsoft.Sent("POST", "devicecode"));

        // The listener is gone once the sign-in came back.
        await Assert.ThrowsAnyAsync<HttpRequestException>(() => Back(url));
    }

    [Fact]
    public async Task A_sign_in_that_is_not_this_connects_own_is_turned_away()
    {
        var admin = await App.SignedIn();
        var url = (await Json(await admin.PostAsJsonAsync("/api/cloud/connect", new { })))["url"]!.GetValue<string>();

        // Another site's page, or a code of someone else's, does not know the state. A page under another name is not this computer's.
        Assert.Equal(HttpStatusCode.BadRequest, await Back(url, state: "guessed").Status());
        Assert.Equal(HttpStatusCode.BadRequest, await Back(url, host: "rabbidlab.example.com").Status());
        Assert.Empty(App.Microsoft.Sent("POST", "/organizations/oauth2/v2.0/token"));

        var still = await Json(await admin.GetAsync("/api/cloud"));
        Assert.False(still["connecting"]!["finished"]!.GetValue<bool>());

        // The real one still works afterwards.
        await Back(url);
        Assert.True((await Finished(admin))["connected"]!.GetValue<bool>());
    }

    [Fact]
    public async Task A_sign_in_declined_at_Microsoft_says_so_and_Connect_starts_a_new_one()
    {
        var admin = await App.SignedIn();
        var url = (await Json(await admin.PostAsJsonAsync("/api/cloud/connect", new { })))["url"]!.GetValue<string>();
        Assert.Contains("declined", await (await Back(url, code: null)).Content.ReadAsStringAsync());

        var now = await Finished(admin);
        Assert.False(now["connected"]!.GetValue<bool>());
        Assert.Equal("The sign-in was declined at Microsoft.", now["connecting"]!["problem"]!.GetValue<string>());

        var again = (await Json(await admin.PostAsJsonAsync("/api/cloud/connect", new { })))["url"]!.GetValue<string>();
        Assert.NotEqual(
            QueryHelpers.ParseQuery(new Uri(url).Query)["state"].ToString(),
            QueryHelpers.ParseQuery(new Uri(again).Query)["state"].ToString());
    }

    [Fact]
    public async Task Connect_is_for_a_browser_on_the_server_and_cancel_closes_the_listener()
    {
        var admin = await App.SignedIn();

        // Reached through a proxy, as from another computer, Microsoft's answer could not come back here: nothing is started.
        using var far = new HttpRequestMessage(HttpMethod.Post, "/api/cloud/connect") { Content = JsonContent.Create(new { }) };
        far.Headers.Add("Via", "1.1 proxy");
        var away = await admin.SendAsync(far);
        Assert.Equal(HttpStatusCode.Conflict, away.StatusCode);
        Assert.True((await away.Content.ReadFromJsonAsync<JsonNode>())!["away"]!.GetValue<bool>());
        Assert.True((await Json(await admin.GetAsync("/api/cloud")))["here"]!.GetValue<bool>());
        Assert.Null(App.Services.GetRequiredService<MicrosoftCloud>().Connecting);

        var url = (await Json(await admin.PostAsJsonAsync("/api/cloud/connect", new { })))["url"]!.GetValue<string>();
        Assert.True((await Json(await admin.PostAsJsonAsync("/api/cloud/cancel", new { })))["cancelled"]!.GetValue<bool>());
        Assert.Null((await Json(await admin.GetAsync("/api/cloud")))["connecting"]);

        for (var i = 0; ; i++)
        {
            try
            {
                await Back(url);
                Assert.True(i < 100, "The listener stayed open after Cancel.");

                await Task.Delay(20);
            }
            catch (HttpRequestException)
            {
                break;
            }
        }

        Assert.Empty(App.Microsoft.Sent("POST", "/organizations/oauth2/v2.0/token"));
    }

    [Fact]
    public async Task Connecting_makes_an_app_registration_that_only_reads_and_keeps_nothing_of_the_admins_sign_in()
    {
        var admin = await Connected();
        var status = await Json(await admin.GetAsync("/api/cloud"));
        Assert.Equal("Northwind Labs", status["tenant"]!.GetValue<string>());
        Assert.Equal("northwindlabs.com", status["domain"]!.GetValue<string>());
        Assert.True(status["exchange"]!.GetValue<bool>());
        Assert.Equal(1, status["subscriptions"]!.GetValue<int>());
        Assert.Equal("Global Reader", status["role"]!.GetValue<string>());
        Assert.False(status["manual"]!.GetValue<bool>());
        Assert.Equal(MicrosoftCloud.GraphPermissions, status["permissions"]!.AsArray().Select(p => p!.GetValue<string>()));
        Assert.DoesNotContain(
            MicrosoftCloud.GraphPermissions,
            p => p.Contains("ReadWrite", StringComparison.Ordinal) && p != "Application.ReadWrite.OwnedBy");

        // The app registration: a certificate to sign in with, only the read permissions, and Exchange as an app.
        var made = JsonNode.Parse(App.Microsoft.SentTo("POST", "https://graph.microsoft.com/v1.0/applications").Single())!;
        Assert.Equal("AsymmetricX509Cert", made["keyCredentials"]![0]!["type"]!.GetValue<string>());
        Assert.False(string.IsNullOrEmpty(made["keyCredentials"]![0]!["key"]!.GetValue<string>()));

        var asked = made["requiredResourceAccess"]!
            .AsArray()
            .SelectMany(r => r!["resourceAccess"]!.AsArray())
            .Select(a => a!["id"]!.GetValue<string>())
            .ToList();

        // never User.ReadWrite.All or Directory.ReadWrite.All, which the tenant also offers
        Assert.Equal(["user-r", "group-r", "exo-app"], asked);
        Assert.Equal(3, App.Microsoft.Sent("POST", "appRoleAssignedTo").Count);
        Assert.Contains(MicrosoftCloud.GlobalReader, App.Microsoft.Sent("POST", "roleManagement/directory/roleAssignments").Single());

        // not Exchange Administrator
        Assert.DoesNotContain(
            "29232cdf-9323-42fd-ade2-1d097af3e4de",
            App.Microsoft.Sent("POST", "roleManagement/directory/roleAssignments").Single());
        Assert.Contains(
            MicrosoftCloud.AzureReader,
            App.Microsoft.Sent("PUT", "subscriptions/sub-1/providers/Microsoft.Authorization/roleAssignments").Single());

        // Kept: the app and its certificate, encrypted. Not kept: the admin's tokens.
        var file = File.ReadAllText(Path.Combine(Data, "cloud.json"));
        Assert.Contains("app-id", file);
        Assert.DoesNotContain(FakeMicrosoft.AdminToken, file);
        Assert.DoesNotContain(FakeMicrosoft.AdminRefresh, file);
        Assert.DoesNotContain("MII", JsonNode.Parse(file)!["certificate"]!.GetValue<string>()[..8]); // not a bare PFX
    }

    [Fact]
    public async Task When_the_permissions_cannot_be_given_the_app_registration_is_deleted_again()
    {
        App.Microsoft.RefusePermissions = true;
        var admin = await App.SignedIn();
        await Back((await Json(await admin.PostAsJsonAsync("/api/cloud/connect", new { })))["url"]!.GetValue<string>());
        var now = await Finished(admin);
        Assert.False(now["connected"]!.GetValue<bool>());

        var problem = now["connecting"]!["problem"]!.GetValue<string>();
        Assert.Contains("Insufficient privileges", problem);
        Assert.Contains("deleted again", problem);
        Assert.Single(App.Microsoft.Sent("DELETE", "graph.microsoft.com/v1.0/applications/app-object"));
        Assert.DoesNotContain(
            "app-id",
            File.Exists(Path.Combine(Data, "cloud.json")) ? File.ReadAllText(Path.Combine(Data, "cloud.json")) : "");
    }

    [Fact]
    public async Task The_lists_are_read_as_the_app_with_its_certificate_page_by_page()
    {
        var admin = await Connected();
        var users = await Json(await admin.GetAsync("/api/cloud/entra/users"));
        Assert.Equal(["Avery Brooks", "Jordan Lee", "Sam Patel"], users.AsArray().Select(u => u!["name"]!.GetValue<string>()));
        Assert.Equal(2, users[0]!["licenses"]!.GetValue<int>());
        Assert.True(users[1]!["synced"]!.GetValue<bool>());

        // The app signed in with a signed statement carrying its certificate's thumbprint, never a secret.
        var signIn = App.Microsoft.Sent("POST", "/tenant-1/oauth2/v2.0/token").First();
        Assert.Contains("grant_type=client_credentials", signIn);
        Assert.Contains("client_id=app-id", signIn);

        var assertion = WebUtility.UrlDecode(
            signIn.Split('&').Single(p => p.StartsWith("client_assertion=", StringComparison.Ordinal))["client_assertion=".Length..]);
        var head = JsonNode.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(Pad(assertion.Split('.')[0]))))!;
        Assert.Equal("RS256", head["alg"]!.GetValue<string>());
        Assert.False(string.IsNullOrEmpty(head["x5t"]!.GetValue<string>()));
        Assert.All(App.Microsoft.Bearers("graph.microsoft.com/v1.0/users"), t => Assert.Equal(FakeMicrosoft.AppToken, t));

        // Exchange Online's cmdlets, anchored to the tenant's onmicrosoft.com domain.
        var boxes = await Json(await admin.GetAsync("/api/cloud/exchange/mailboxes"));
        Assert.Equal("Shared", boxes[0]!["kind"]!.GetValue<string>());
        Assert.Equal(
            ["info@northwindlabs.com", "info2@northwindlabs.com"],
            boxes[0]!["addresses"]!.AsArray().Select(a => a!.GetValue<string>()));
        Assert.Contains("Get-Mailbox", App.Microsoft.Sent("POST", "adminapi/beta/tenant-1/InvokeCommand").Single());
        Assert.Equal("UPN:SystemMailbox{bb558c35-97f1-4cb9-8ff7-d53741dc928c}@northwindlabs.onmicrosoft.com", App.Microsoft.Anchor);
    }

    [Fact]
    public async Task Connecting_takes_Confirm_its_you_and_the_lists_wait_for_a_connection()
    {
        var admin = await App.SignedIn(confirmed: false);
        var refused = await admin.PostAsJsonAsync("/api/cloud/connect", new { });
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.NotNull((await refused.Content.ReadFromJsonAsync<JsonNode>())!["confirm"]);
        Assert.Null(App.Services.GetRequiredService<MicrosoftCloud>().Connecting);

        var users = await admin.GetAsync("/api/cloud/entra/users");
        Assert.Equal(HttpStatusCode.BadRequest, users.StatusCode);
        Assert.Contains("not connected", await users.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Disconnecting_deletes_the_app_registration_and_forgets_the_tenant()
    {
        var admin = await Connected();
        var answer = await Json(await admin.PostAsJsonAsync("/api/cloud/disconnect", new { }));
        Assert.Null(answer["problem"]?.GetValue<string>());
        Assert.Single(App.Microsoft.Sent("DELETE", "graph.microsoft.com/v1.0/applications/app-object"));

        var status = await Json(await admin.GetAsync("/api/cloud"));
        Assert.False(status["connected"]!.GetValue<bool>());
        Assert.Null(status["tenant"]?.GetValue<string>());
        Assert.DoesNotContain("app-id", File.ReadAllText(Path.Combine(Data, "cloud.json")));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Disconnecting_while_it_is_being_connected_stays_disconnected(bool isManual)
    {
        const string tenant = "11111111-2222-3333-4444-555555555555";
        App.Microsoft.Tenant = tenant;
        var reached = new TaskCompletionSource();
        var goOn = new TaskCompletionSource();
        App.Microsoft.Wait = url =>
        {
            if (!url.StartsWith("https://management.azure.com", StringComparison.Ordinal))
            {
                return Task.CompletedTask;
            }

            reached.TrySetResult();
            return goOn.Task;
        };
        var admin = await App.SignedIn();
        if (isManual)
        {
            await Json(await admin.PostAsJsonAsync("/api/cloud/manual/script", new { }));
            await Json(await admin.PostAsJsonAsync("/api/cloud/manual", new { tenant, app = "aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee" }));
        }
        else
        {
            await Back((await Json(await admin.PostAsJsonAsync("/api/cloud/connect", new { })))["url"]!.GetValue<string>());
        }

        await reached.Task.WaitAsync(TimeSpan.FromSeconds(20));
        var connecting = App.Services.GetRequiredService<MicrosoftCloud>().Connecting!;

        await Json(await admin.PostAsJsonAsync("/api/cloud/disconnect", new { }));
        goOn.SetResult();
        for (var i = 0; i < 400 && !connecting.Finished; i++)
        {
            await Task.Delay(20);
        }

        Assert.Equal("Connecting was cancelled.", connecting.Problem);
        Assert.False((await Json(await admin.GetAsync("/api/cloud")))["connected"]!.GetValue<bool>());

        if (!isManual)
        {
            Assert.Single(App.Microsoft.Sent("DELETE", "graph.microsoft.com/v1.0/applications/app-object"));
        }
    }

    [Fact]
    public async Task Set_up_manually_gives_a_script_and_connects_the_app_it_made_with_no_sign_in_here()
    {
        const string tenant = "11111111-2222-3333-4444-555555555555";
        const string made = "aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee";
        App.Microsoft.Tenant = tenant;
        App.Microsoft.NotYet = 2; // Microsoft needs a moment to know a new app
        var admin = await App.SignedIn();

        // The script: what Connect would do, for an administrator to run themselves, carrying only the public half of a certificate made here.
        var first = await Json(await admin.PostAsJsonAsync("/api/cloud/manual/script", new { }));
        var script = first["script"]!.GetValue<string>();
        Assert.Contains("AsymmetricX509Cert", script);
        Assert.Contains(MicrosoftCloud.GlobalReader, script);
        Assert.Contains("code_challenge_method=S256", script);
        Assert.All(MicrosoftCloud.GraphPermissions, p => Assert.Contains($"'{p}'", script));
        Assert.DoesNotContain("devicecode", script, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("PRIVATE KEY", script);
        Assert.DoesNotContain("{", script.Split('\n').First(l => l.StartsWith("$certificate", StringComparison.Ordinal)));

        // the same certificate until it is used
        Assert.Equal(script, (await Json(await admin.PostAsJsonAsync("/api/cloud/manual/script", new { })))["script"]!.GetValue<string>());
        Assert.False(
            string.IsNullOrEmpty(JsonNode.Parse(File.ReadAllText(Path.Combine(Data, "cloud.json")))!["pending"]?.GetValue<string>()));

        // Two IDs, nothing else.
        Assert.Equal(
            HttpStatusCode.BadRequest,
            await admin.PostAsJsonAsync("/api/cloud/manual", new { tenant = "contoso.com", app = made }).Status());

        await Json(await admin.PostAsJsonAsync("/api/cloud/manual", new { tenant, app = made }));
        var now = await Finished(admin);
        Assert.Null(now["connecting"]?["problem"]?.GetValue<string>());
        Assert.True(now["connected"]!.GetValue<bool>());
        Assert.True(now["manual"]!.GetValue<bool>());
        Assert.True(now["connecting"]!["manual"]!.GetValue<bool>());
        Assert.Equal(MicrosoftCloud.ManualSteps, now["connecting"]!["at"]!.GetValue<int>());
        Assert.Equal("Northwind Labs", now["tenant"]!.GetValue<string>());
        Assert.True(now["exchange"]!.GetValue<bool>());
        Assert.Equal(1, now["subscriptions"]!.GetValue<int>());

        // It signed in as the app, with the certificate, in that tenant. No administrator's sign-in came near the server.
        Assert.All(App.Microsoft.Sent("POST", $"/{tenant}/oauth2/v2.0/token"), b => Assert.Contains($"client_id={made}", b));
        Assert.True(App.Microsoft.Sent("POST", $"/{tenant}/oauth2/v2.0/token").Count >= 3);
        Assert.Empty(App.Microsoft.Sent("POST", "/organizations/oauth2/v2.0/token"));
        Assert.Empty(App.Microsoft.Sent("POST", "https://graph.microsoft.com/v1.0/applications"));

        var file = JsonNode.Parse(File.ReadAllText(Path.Combine(Data, "cloud.json")))!;
        Assert.Null(file["pending"]?.GetValue<string>());
        Assert.Equal(made, file["appId"]!.GetValue<string>());

        // The lists read through it, and Disconnect deletes the app by its App ID.
        Assert.Equal(3, (await Json(await admin.GetAsync("/api/cloud/entra/users"))).AsArray().Count);
        Assert.Null((await Json(await admin.PostAsJsonAsync("/api/cloud/disconnect", new { })))["problem"]?.GetValue<string>());
        Assert.Single(App.Microsoft.Sent("DELETE", $"graph.microsoft.com/v1.0/applications(appId='{made}')"));
    }

    [Fact]
    public async Task Set_up_manually_says_when_Microsoft_does_not_know_the_app()
    {
        App.Microsoft.Tenant = "11111111-2222-3333-4444-555555555555";
        App.Microsoft.NotYet = 99;
        App.Services.GetRequiredService<MicrosoftCloud>().SettleTries = 2;
        var admin = await App.SignedIn();

        // Not before the script was shown: there is no certificate to sign in with.
        var early = await admin.PostAsJsonAsync("/api/cloud/manual", new
        {
            tenant = "11111111-2222-3333-4444-555555555555",
            app = "aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee",
        });
        Assert.Equal(HttpStatusCode.BadRequest, early.StatusCode);

        await Json(await admin.PostAsJsonAsync("/api/cloud/manual/script", new { }));
        await Json(await admin.PostAsJsonAsync("/api/cloud/manual", new
        {
            tenant = "11111111-2222-3333-4444-555555555555",
            app = "aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee",
        }));
        var now = await Finished(admin);
        Assert.False(now["connected"]!.GetValue<bool>());
        Assert.Contains("does not know that app", now["connecting"]!["problem"]!.GetValue<string>());

        // the script still works
        Assert.False(
            string.IsNullOrEmpty(JsonNode.Parse(File.ReadAllText(Path.Combine(Data, "cloud.json")))!["pending"]?.GetValue<string>()));
    }

    [Fact]
    public async Task Losing_the_network_after_the_app_is_made_still_connects_and_says_what_is_missing()
    {
        App.Microsoft.IsDown = url => url.Contains("roleManagement", StringComparison.Ordinal)
            || url.StartsWith("https://management.azure.com", StringComparison.Ordinal);
        var admin = await App.SignedIn();
        await Back((await Json(await admin.PostAsJsonAsync("/api/cloud/connect", new { })))["url"]!.GetValue<string>());

        var now = await Finished(admin);

        Assert.Null(now["connecting"]!["problem"]?.GetValue<string>());
        Assert.True(now["connected"]!.GetValue<bool>());
        Assert.False(now["exchange"]!.GetValue<bool>());

        var notes = now["notes"]!.AsArray().Select(note => note!.GetValue<string>()).ToList();
        Assert.Contains(
            notes,
            note =>
                note.StartsWith("Exchange: the Global Reader role could not be given (Could not reach Microsoft", StringComparison.Ordinal));
        Assert.Contains(notes, note => note.StartsWith("Azure: Could not reach Microsoft", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_tenant_without_Exchange_connects_too()
    {
        App.Microsoft.HasNoExchange = true;
        var admin = await Connected();

        var made = JsonNode.Parse(App.Microsoft.SentTo("POST", "https://graph.microsoft.com/v1.0/applications").Single())!;

        Assert.Single(made["requiredResourceAccess"]!.AsArray());
        Assert.Contains(
            "2 Microsoft Graph permissions",
            (await Json(await admin.GetAsync("/api/cloud")))["connecting"]!["done"]!.AsArray().Select(done => done!.GetValue<string>()));
    }

    [Fact]
    public async Task Disconnecting_works_while_Microsoft_is_out_of_reach_and_says_what_is_left_behind()
    {
        var admin = await Connected();
        App.Microsoft.IsDown = _ => true;

        var problem = (await Json(await admin.PostAsJsonAsync("/api/cloud/disconnect", new { })))["problem"]!.GetValue<string>();

        Assert.Contains("app-id could not be deleted", problem);
        Assert.Contains("App registrations", problem);
        Assert.False((await Json(await admin.GetAsync("/api/cloud")))["connected"]!.GetValue<bool>());
    }

    [Fact]
    public async Task A_certificate_this_server_can_no_longer_read_says_so_and_disconnecting_still_works()
    {
        var path = Path.Combine(Data, "cloud.json");
        var lost = Convert.ToBase64String(RandomNumberGenerator.GetBytes(64));
        File.WriteAllText(path, $$"""{ "tenant": "tenant-1", "appId": "app-id", "certificate": "{{lost}}", "pending": "{{lost}}" }""");
        var admin = await App.SignedIn();

        var users = await admin.GetAsync("/api/cloud/entra/users");
        Assert.Equal(HttpStatusCode.BadRequest, users.StatusCode);
        Assert.Contains("can no longer read", await users.Content.ReadAsStringAsync());

        Assert.Contains(
            "can no longer read",
            (await Json(await admin.PostAsJsonAsync("/api/cloud/disconnect", new { })))["problem"]!.GetValue<string>());
    }

    [Fact]
    public async Task A_script_certificate_this_server_lost_the_keys_for_is_replaced()
    {
        var lost = Convert.ToBase64String(RandomNumberGenerator.GetBytes(64));
        File.WriteAllText(Path.Combine(Data, "cloud.json"), $$"""{ "pending": "{{lost}}" }""");
        var admin = await App.SignedIn();

        var script = (await Json(await admin.PostAsJsonAsync("/api/cloud/manual/script", new { })))["script"]!.GetValue<string>();

        Assert.Contains("$certificate = 'MII", script);
    }

    [Fact]
    public async Task An_answer_nobody_can_read_is_an_error_on_the_page_not_a_crash()
    {
        var admin = await Connected();
        App.Microsoft.Garbage = "<html>Down for maintenance</html>";

        var users = await admin.GetAsync("/api/cloud/entra/users");

        Assert.Equal(HttpStatusCode.BadRequest, users.StatusCode);
        Assert.Contains("Could not reach Microsoft", await users.Content.ReadAsStringAsync());
    }

    private static string Pad(string b64) => b64.Replace('-', '+').Replace('_', '/') + new string('=', (4 - b64.Length % 4) % 4);
}
