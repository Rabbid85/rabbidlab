using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed class RecoveryTests : AppTests
{
    private const string Passphrase = "correct horse battery staple";

    // joined and approved, with the uninstall code Devices shows
    private async Task<(string Id, string Secret, string Code)> Computer(HttpClient admin, string computer)
    {
        var (id, secret) = await App.JoinWithSecret(computer);
        await admin.Approve(id);
        var code = (await admin.PostAsync($"/api/clients/{id}/code", null).Json()).Text("code");
        return (id, secret, code);
    }

    [Fact]
    public async Task The_file_is_made_under_a_passphrase_and_nothing_else_opens_it()
    {
        var admin = await App.SignedIn();
        var (id, _, code) = await Computer(admin, "PC-SHOP");

        var weak = await admin.PostAsJsonAsync("/api/recovery/make", new { passphrase = "too short" });
        var made = await admin.PostAsJsonAsync("/api/recovery/make", new { passphrase = Passphrase }).Json();
        var file = made.Text("file");
        var (contents, read, problem) = Recovery.Open(file, Passphrase);
        var (wrong, _, wrongWhy) = Recovery.Open(file, "another passphrase entirely");
        var (changed, _, changedWhy) = Recovery.Open(file.Replace("\"computers\": 1", "\"computers\": 9"), Passphrase);

        // one byte of the sealed part
        var web = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var parts = JsonSerializer.Deserialize<RecoveryFile>(file, web)!;
        var bytes = Convert.FromBase64String(parts.Data);
        bytes[5] ^= 1;
        parts.Data = Convert.ToBase64String(bytes);
        var (broken, _, brokenWhy) = Recovery.Open(JsonSerializer.Serialize(parts, web), Passphrase);
        var (none, _, noneWhy) = Recovery.Open("{ \"hello\": 1 }", Passphrase);
        var looked = await admin.PostAsJsonAsync("/api/recovery/look", new { file }).Json();
        var state = await admin.GetJson("/api/recovery");
        var log = await admin.GetStringAsync("/api/activity");

        Assert.Equal(HttpStatusCode.BadRequest, weak.StatusCode);
        Assert.EndsWith(".json", made.Text("name"));
        Assert.Null(problem);

        var computer = Assert.Single(contents!.Computers);
        Assert.Equal((id, "PC-SHOP"), (computer.Id, computer.Computer));
        Assert.Equal(code.Replace("-", ""), computer.Code!.Replace("-", ""));
        Assert.Equal(1, read!.Computers);

        // sealed, nothing in the file says what's in it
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
        Assert.Equal(1, looked.Number("computers"));
        Assert.Equal(1, state.Number("computers"));
        Assert.Contains("Made a recovery file", log);
        Assert.DoesNotContain(Passphrase, log);
    }

    [Fact]
    public async Task A_new_server_that_restores_the_file_is_the_lost_one_to_its_computers()
    {
        var admin = await App.SignedIn();
        var (id, secret, code) = await Computer(admin, "PC-SHOP");
        var (other, _, _) = await Computer(admin, "PC-ACCOUNTING");
        var identity = App.Services.GetRequiredService<ServerIdentity>().Public();
        var file = (await admin.PostAsJsonAsync("/api/recovery/make", new { passphrase = Passphrase }).Json()).Text("file");

        using var next = new TestApp(Directory.CreateDirectory(At("rebuilt")).FullName);
        var owner = await next.SignedIn();
        var stranger = await next.ClientOf(id, secret).PostAsJsonAsync("/api/clients/checkin", new
        {
            computer = "PC-SHOP",
            os = "Windows 11 Pro",
            version = "1.1.650",
        });
        var before = next.Services.GetRequiredService<ServerIdentity>().Public();
        var wrong = await owner.PostAsJsonAsync("/api/recovery/restore", new { file, passphrase = "not the passphrase at all" });
        var restored = await owner.PostAsJsonAsync("/api/recovery/restore", new { file, passphrase = Passphrase }).Json();
        var after = next.Services.GetRequiredService<ServerIdentity>().Public();
        var known = await next.ClientOf(id, secret).PostAsJsonAsync("/api/clients/checkin", new
        {
            computer = "PC-SHOP",
            os = "Windows 11 Pro",
            version = "1.1.650",
        }).Json();
        var listed = (await owner.GetJson("/api/clients")).EnumerateArray().ToList();
        var codeThere = (await owner.PostAsync($"/api/clients/{id}/code", null).Json()).Text("code");
        var again = await owner.PostAsJsonAsync("/api/recovery/restore", new { file, passphrase = Passphrase }).Json();

        // after a restart it's still the lost server
        var kept = next.Services.GetRequiredService<ServerIdentity>().Sign("0123456789abcdef0123456789abcdef", "AB12");

        Assert.Equal(HttpStatusCode.Unauthorized, stranger.StatusCode);
        Assert.NotEqual(identity, before);
        Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
        Assert.Equal((2, 0), (restored.Number("added"), restored.Number("here")));
        Assert.Equal(identity, after);
        Assert.True(known.Is("approved"));
        Assert.Equal(identity.Modulus, known.GetProperty("identity").Text("modulus"));
        Assert.Equal(2, listed.Count);
        Assert.Contains(listed, c => c.Text("id") == other && !c.Is("online"));
        Assert.Equal(code, codeThere);
        Assert.Equal((0, 2), (again.Number("added"), again.Number("here")));
        Assert.NotEmpty(kept);
    }

    [Fact]
    public async Task Only_a_role_that_may_makes_or_restores_one()
    {
        var admin = await App.SignedIn();
        var role = await admin.PostAsJsonAsync("/api/roles", new { name = "Help desk", color = "#5FD4A0" }).Id();
        await admin.PostAsJsonAsync($"/api/roles/{role}", new
        {
            name = "Help desk",
            color = "#5FD4A0",
            permissions = new[] { "seats.view", "seats.remove", "seats.settings" },
        }).Ok();
        await admin.PostAsJsonAsync("/api/accounts", new { username = "desk1", password = "user password", roles = new[] { role } }).Ok();
        var desk = await App.SignedIn("desk1", "user password");

        Assert.Equal(HttpStatusCode.Forbidden, await desk.GetAsync("/api/recovery").Status());
        Assert.Equal(HttpStatusCode.Forbidden, await desk.PostAsJsonAsync("/api/recovery/make", new { passphrase = Passphrase }).Status());
        Assert.Equal(
            HttpStatusCode.Forbidden,
            await desk.PostAsJsonAsync("/api/recovery/restore", new { file = "{}", passphrase = Passphrase }).Status());
    }
}
