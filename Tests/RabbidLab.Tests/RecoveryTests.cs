using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

/// <summary>The recovery file: made under a passphrase, opened by nothing else, and restored into a new server that the lost server's computers then take for their own.</summary>
public sealed class RecoveryTests : IDisposable
{
    private const string Passphrase = "correct horse battery staple";
    private readonly string data = Path.Combine(Path.GetTempPath(), "rabbidlab-recovery-" + Guid.NewGuid().ToString("N"));
    private readonly string rebuilt = Path.Combine(Path.GetTempPath(), "rabbidlab-recovery-new-" + Guid.NewGuid().ToString("N"));
    private readonly TestApp app;

    public RecoveryTests()
    {
        Directory.CreateDirectory(data);
        Directory.CreateDirectory(rebuilt);
        app = new TestApp(data);
    }

    public void Dispose()
    {
        app.Dispose();
        foreach (var dir in new[] { data, rebuilt })
        {
            try
            {
                Directory.Delete(dir, recursive: true);
            }
            catch (IOException)
            {
                // Left for the temp folder's own cleanup.
            }
        }
    }

    private static async Task<JsonElement> Json(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>();

    // A computer that joined and was approved; its id, its secret, and its uninstall code as Devices shows it.
    private static async Task<(string Id, string Secret, string Code)> Computer(TestApp on, HttpClient admin, string computer)
    {
        var joined = await Json(await on.CreateClient().PostAsJsonAsync("/api/clients/join", new { computer, os = "Windows 11 Pro", version = "1.1.509" }));
        var id = joined.GetProperty("id").GetString()!;
        (await admin.PostAsync($"/api/clients/{id}/approve", null)).EnsureSuccessStatusCode();
        var code = (await Json(await admin.PostAsync($"/api/clients/{id}/code", null))).GetProperty("code").GetString()!;
        return (id, joined.GetProperty("secret").GetString()!, code);
    }

    private static HttpClient As(TestApp on, string id, string secret)
    {
        var client = on.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("RabbidLab-Client", $"{id}:{secret}");
        return client;
    }

    [Fact]
    public async Task The_file_is_made_under_a_passphrase_and_nothing_else_opens_it()
    {
        var admin = await app.SignedIn();
        var (id, _, code) = await Computer(app, admin, "PC-SHOP");

        var weak = await admin.PostAsJsonAsync("/api/recovery/make", new { passphrase = "too short" });
        var made = await Json(await admin.PostAsJsonAsync("/api/recovery/make", new { passphrase = Passphrase }));
        var file = made.GetProperty("file").GetString()!;
        var (contents, read, problem) = Recovery.Open(file, Passphrase);
        var (wrong, _, wrongWhy) = Recovery.Open(file, "another passphrase entirely");
        var (changed, _, changedWhy) = Recovery.Open(file.Replace("\"computers\": 1", "\"computers\": 9"), Passphrase);
        // One byte of the sealed part changed.
        var web = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var parts = JsonSerializer.Deserialize<RecoveryFile>(file, web)!;
        var bytes = Convert.FromBase64String(parts.Data);
        bytes[5] ^= 1;
        parts.Data = Convert.ToBase64String(bytes);
        var (broken, _, brokenWhy) = Recovery.Open(JsonSerializer.Serialize(parts, web), Passphrase);
        var (none, _, noneWhy) = Recovery.Open("{ \"hello\": 1 }", Passphrase);
        var looked = await Json(await admin.PostAsJsonAsync("/api/recovery/look", new { file }));
        var state = await admin.GetFromJsonAsync<JsonElement>("/api/recovery");
        var log = await admin.GetStringAsync("/api/activity");

        Assert.Equal(HttpStatusCode.BadRequest, weak.StatusCode);
        Assert.EndsWith(".json", made.GetProperty("name").GetString());
        Assert.Null(problem);
        var computer = Assert.Single(contents!.Computers);
        Assert.Equal((id, "PC-SHOP"), (computer.Id, computer.Computer));
        Assert.Equal(code.Replace("-", ""), computer.Code!.Replace("-", ""));
        Assert.Equal(1, read!.Computers);
        // Nothing in the file says what is in it without the passphrase.
        Assert.DoesNotContain(computer.Code!, file);
        Assert.DoesNotContain(computer.SecretHash, file);
        Assert.DoesNotContain(contents.Identity[..40], file);
        Assert.Null(wrong);
        Assert.Contains("passphrase is incorrect", wrongWhy);
        Assert.NotNull(changed); // what is in the clear is not what is trusted: the sealed part is
        Assert.Null(changedWhy);
        Assert.Null(broken);
        Assert.Contains("has been changed", brokenWhy);
        Assert.Null(none);
        Assert.Contains("not a", noneWhy);
        Assert.Equal(1, looked.GetProperty("computers").GetInt32());
        Assert.Equal(1, state.GetProperty("computers").GetInt32());
        Assert.Contains("Made a recovery file", log);
        Assert.DoesNotContain(Passphrase, log);
    }

    [Fact]
    public async Task A_new_server_that_restores_the_file_is_the_lost_one_to_its_computers()
    {
        var admin = await app.SignedIn();
        var (id, secret, code) = await Computer(app, admin, "PC-SHOP");
        var (other, _, _) = await Computer(app, admin, "PC-ACCOUNTING");
        var identity = app.Services.GetRequiredService<ServerIdentity>().Public();
        var file = (await Json(await admin.PostAsJsonAsync("/api/recovery/make", new { passphrase = Passphrase }))).GetProperty("file").GetString()!;

        using var next = new TestApp(rebuilt);
        var owner = await next.SignedIn();
        var stranger = await As(next, id, secret).PostAsJsonAsync("/api/clients/checkin", new { computer = "PC-SHOP", os = "Windows 11 Pro", version = "1.1.509" });
        var before = next.Services.GetRequiredService<ServerIdentity>().Public();
        var wrong = await owner.PostAsJsonAsync("/api/recovery/restore", new { file, passphrase = "not the passphrase at all" });
        var restored = await Json(await owner.PostAsJsonAsync("/api/recovery/restore", new { file, passphrase = Passphrase }));
        var after = next.Services.GetRequiredService<ServerIdentity>().Public();
        var known = await Json(await As(next, id, secret).PostAsJsonAsync("/api/clients/checkin", new { computer = "PC-SHOP", os = "Windows 11 Pro", version = "1.1.509" }));
        var listed = (await owner.GetFromJsonAsync<JsonElement>("/api/clients")).EnumerateArray().ToList();
        var codeThere = (await Json(await owner.PostAsync($"/api/clients/{id}/code", null))).GetProperty("code").GetString();
        var again = await Json(await owner.PostAsJsonAsync("/api/recovery/restore", new { file, passphrase = Passphrase }));
        // The identity is kept on the new server, so it is still the lost one after a restart.
        var kept = next.Services.GetRequiredService<ServerIdentity>().Sign("0123456789abcdef0123456789abcdef", "AB12");

        Assert.Equal(HttpStatusCode.Unauthorized, stranger.StatusCode);
        Assert.NotEqual(identity, before);
        Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
        Assert.Equal((2, 0), (restored.GetProperty("added").GetInt32(), restored.GetProperty("here").GetInt32()));
        Assert.Equal(identity, after);
        Assert.True(known.GetProperty("approved").GetBoolean());
        Assert.Equal(identity.Modulus, known.GetProperty("identity").GetProperty("modulus").GetString());
        Assert.Equal(2, listed.Count);
        Assert.Contains(listed, c => c.GetProperty("id").GetString() == other && !c.GetProperty("online").GetBoolean());
        Assert.Equal(code, codeThere);
        Assert.Equal((0, 2), (again.GetProperty("added").GetInt32(), again.GetProperty("here").GetInt32()));
        Assert.NotEmpty(kept);
    }

    [Fact]
    public async Task Only_a_role_that_may_makes_or_restores_one()
    {
        var admin = await app.SignedIn();
        var role = (await Json(await admin.PostAsJsonAsync("/api/roles", new { name = "Help desk", color = "#5FD4A0" }))).GetProperty("id").GetString();
        (await admin.PostAsJsonAsync($"/api/roles/{role}", new { name = "Help desk", color = "#5FD4A0", permissions = new[] { "seats.view", "seats.remove", "seats.settings" } })).EnsureSuccessStatusCode();
        (await admin.PostAsJsonAsync("/api/accounts", new { username = "desk1", password = "user password", roles = new[] { role } })).EnsureSuccessStatusCode();
        var desk = await app.SignedIn("desk1", "user password");

        Assert.Equal(HttpStatusCode.Forbidden, (await desk.GetAsync("/api/recovery")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await desk.PostAsJsonAsync("/api/recovery/make", new { passphrase = Passphrase })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await desk.PostAsJsonAsync("/api/recovery/restore", new { file = "{}", passphrase = Passphrase })).StatusCode);
    }
}
