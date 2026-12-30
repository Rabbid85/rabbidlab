using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed class ChangesTests : AppTests
{
    private const string Lab = "OU=Lab,DC=contoso,DC=com";
    private const string Jordan = $"CN=Jordan Reyes,{Lab}";
    private const string Staff = $"CN=Lab Staff,{Lab}";
    private const string Pat = $"CN=Pat Primary,{Lab}";
    private static readonly CancellationToken None = CancellationToken.None;
    // null leaves a field as it is
    private static readonly UserEdit NewFields = new(null, null, null, null, null, null, null, null, null, null, null);
    private readonly FakeLdap ad = new();
    private readonly LiveLdap live;

    public ChangesTests()
    {
        live = new LiveLdap(ad);
        App.Ldap = live.Open;
        App.MoreSwaps = services => services.UseRealTools();

        // undo finds a user by this after a move
        Row(Jordan).Values["objectGUID"] = [Guid.NewGuid().ToByteArray()];
    }

    private DirectoryTools Tools => App.Services.GetRequiredService<DirectoryTools>();

    private ChangeJournal Journal => App.Services.GetRequiredService<ChangeJournal>();

    private Task Connect() =>
        Tools.Connect(new SetupForm("contoso.com", "svc-existing", "right", Existing: true, null, null, Lab), "admin", None);

    private FakeLdap.Item Row(string dn) => ad.Rows.Single(row => string.Equals(row.Dn, dn, StringComparison.OrdinalIgnoreCase));

    private static string? Value(FakeLdap.Item row, string attribute) =>
        row.Values.GetValueOrDefault(attribute)?.FirstOrDefault() as string;

    private static List<string> Values(FakeLdap.Item row, string attribute) =>
        [.. (row.Values.GetValueOrDefault(attribute) ?? []).OfType<string>()];

    private void TurnOnTheRecycleBin() => ad.Add(
        "CN=Recycle Bin Feature,CN=Optional Features,CN=Directory Service,CN=Windows NT,CN=Services,CN=Configuration,DC=contoso,DC=com",
        (
            "msDS-EnabledFeatureBL",
            "CN=NTDS Settings,CN=DC01,CN=Servers,CN=Default-First-Site-Name,CN=Sites,CN=Configuration,DC=contoso,DC=com"));

    private async Task<Change?> Made(string permission, Func<Task> work, bool confirm = false)
    {
        var note = new ChangeNote(Journal, permission, confirm);
        ChangeNote.Set(note);
        try
        {
            await work();
        }
        finally
        {
            ChangeNote.Set(null);
        }

        return note.Keep("admin", "10.0.0.5", "A change");
    }

    private async Task<string> Undo(Change change)
    {
        var note = new ChangeNote(Journal, change.Permission, change.Confirm);
        note.Undoing(change);
        ChangeNote.Set(note);
        try
        {
            return await Tools.Undo(change, None);
        }
        finally
        {
            ChangeNote.Set(null);
        }
    }

    private static Task<ToolProblem> Refused(Func<Task> work) => Assert.ThrowsAsync<ToolProblem>(work);

    [Fact]
    public async Task Each_kind_of_write_keeps_its_values_before_and_after()
    {
        await Connect();
        var disabled = await Made(Permissions.AdEnable, () => Tools.Enable("jreyes", false, None));
        var smartcard = await Made(Permissions.AdChange, () => Tools.SetFlag("jreyes", "smartcard", true, None));
        var must = await Made(Permissions.AdPassword, () => Tools.SetFlag("jreyes", "mustchange", true, None));
        var expires = await Made(Permissions.AdChange, () => Tools.SetExpiry("jreyes", new DateOnly(2026, 12, 31), None));
        var edited = await Made(
            Permissions.AdChange,
            () => Tools.Edit("jreyes", NewFields with { Description = "Field tech", Title = "Tech", Department = "Sales" }, None));
        var joined = await Made(Permissions.AdGroups, () => Tools.ChangeGroups("jreyes", [Staff], [], None), confirm: true);
        var members = await Made(Permissions.AdGroups, () => Tools.ChangeMembers(Staff, [Pat], [], None), confirm: true);
        var moved = await Made(Permissions.AdChange, () => Tools.Move("jreyes", $"OU=People,{Lab}", None));
        var renamed = await Made(Permissions.AdChange, () => Tools.Rename("jreyes", "Jordan Reyes-Hall", None));
        var group = await Made(Permissions.AdChange, () => Tools.EditObject(new ObjectEdit(Staff, "Lab people", null, null, null), None));
        var computer = await Made(Permissions.AdChange, () => Tools.MoveObject($"CN=PC1,{Lab}", $"OU=People,{Lab}", None));
        var computerOff = await Made(Permissions.AdEnable, () => Tools.EnableComputer("PC1", false, None));
        var same = await Made(Permissions.AdEnable, () => Tools.EnableComputer("PC1", false, None));

        Assert.Equal(
            ("Account", "Enabled", "Disabled"),
            (disabled!.Steps[0].Label, disabled.Steps[0].Before[0], disabled.Steps[0].After[0]));
        Assert.Equal(("bit", 2, false), (disabled.Steps[0].Undo!.Kind, disabled.Steps[0].Undo!.Bit, disabled.Steps[0].Undo!.On));
        Assert.Equal(
            ("Smart card required", "No", "Yes"),
            (smartcard!.Steps[0].Label, smartcard.Steps[0].Before[0], smartcard.Steps[0].After[0]));
        Assert.Equal("mustchange", must!.Steps[0].Undo!.Kind);
        Assert.Equal(["Never"], expires!.Steps[0].Before);
        Assert.Equal(["End of 2026-12-31"], expires.Steps[0].After);
        Assert.Equal(["Description", "Job title", "Department"], edited!.Steps.Select(s => s.Label));
        Assert.Equal((0, "Sales"), (edited.Steps[2].Before.Count, edited.Steps[2].After[0]));
        Assert.Equal(("Member of", 0, "Lab Staff"), (joined!.Steps[0].Label, joined.Steps[0].Before.Count, joined.Steps[0].After[0]));
        Assert.Equal([Staff], joined.Steps[0].Undo!.Remove);
        Assert.True(joined.Confirm);
        Assert.Equal(Permissions.AdGroups, joined.Permission);
        Assert.Equal(["Jordan Reyes"], members!.Steps[0].Before);
        Assert.Equal(["Jordan Reyes", "Pat Primary"], members.Steps[0].After);
        Assert.Equal(("Lab", "Lab / People"), (moved!.Steps[0].Before[0], moved.Steps[0].After[0]));
        Assert.Equal($"CN=Jordan Reyes,OU=People,{Lab}", moved.Object.Dn);
        Assert.NotNull(moved.Object.Guid);
        Assert.Equal(["Name", "Display name"], renamed!.Steps.Select(s => s.Label));
        Assert.Equal(("Jordan Reyes-Hall", $"CN=Jordan Reyes-Hall,OU=People,{Lab}"), (renamed.Object.Name, renamed.Object.Dn));
        Assert.Equal(("Description", "group"), (group!.Steps[0].Label, group.Object.Kind));
        Assert.Equal(("computer", "Lab / People"), (computer!.Object.Kind, computer.Steps[0].After[0]));
        Assert.Equal("Disabled", computerOff!.Steps[0].After[0]);
        Assert.Null(same);
        Change?[] all = [disabled, smartcard, must, expires, edited, joined, members, moved, renamed, group, computer, computerOff];
        Assert.All(all, change => Assert.Null(change!.Why));
    }

    [Fact]
    public async Task Changes_that_cannot_be_undone_are_kept_with_why()
    {
        await Connect();
        var password = await Made(Permissions.AdPassword, () => Tools.Password("jreyes", "New pass 1", true, None), confirm: true);
        var unlocked = await Made(Permissions.AdPassword, () => Tools.Unlock("jreyes", None));
        var created = await Made(
            Permissions.AdCreate,
            () =>
                Tools.Create(
                    new NewAdUser("New", "Person", null, "nperson", null, null, false, true, false, null, null, null, null),
                    "Pass word 1",
                    None),
            confirm: true);
        var gone = await Made(Permissions.AdDelete, () => Tools.Delete("pat", None));

        Assert.Contains("previous password is not stored", password!.Why);
        Assert.Equal(["Password", "Must change password at next sign-in"], password.Steps.Select(s => s.Label));
        Assert.Contains("unlock cannot be undone", unlocked!.Why);
        Assert.Equal("Undoing a create would delete the user. Delete the user instead.", created!.Why);
        Assert.Equal("The AD Recycle Bin is not enabled, so the deleted user cannot be restored.", gone!.Why);

        var refused = await Refused(() => Undo(password));
        Assert.Contains("cannot be undone", refused.Message);
    }

    [Fact]
    public async Task Undo_puts_each_kind_back()
    {
        await Connect();
        TurnOnTheRecycleBin();
        var title = await Made(
            Permissions.AdChange,
            () => Tools.Edit("jreyes", NewFields with { Title = "Tech" }, None));
        var joined = await Made(Permissions.AdGroups, () => Tools.ChangeGroups("jreyes", [Staff], [], None));
        var disabled = await Made(Permissions.AdEnable, () => Tools.Enable("jreyes", false, None));
        var expires = await Made(Permissions.AdChange, () => Tools.SetExpiry("jreyes", new DateOnly(2027, 1, 31), None));
        var moved = await Made(Permissions.AdChange, () => Tools.Move("jreyes", $"OU=People,{Lab}", None));
        var renamed = await Made(Permissions.AdChange, () => Tools.Rename("jreyes", "Jordan Hall", None));
        var members = await Made(Permissions.AdGroups, () => Tools.ChangeMembers(Staff, [Pat], [], None));
        var patGuid = Guid.NewGuid();
        Row(Pat).Values["objectGUID"] = [patGuid.ToByteArray()];
        var deleted = await Made(Permissions.AdDelete, () => Tools.Delete("pat", None));

        // newest first, as Activity does for several
        var said = new List<string>();
        foreach (var change in new[] { deleted, members, renamed, moved, expires, disabled, joined, title })
        {
            said.Add(await Undo(change!));
        }

        var jordan = Row(Jordan);
        Assert.Null(Value(jordan, "title"));
        Assert.Equal("Jordan Reyes", Value(jordan, "displayName"));
        Assert.Equal("512", Value(jordan, "userAccountControl"));
        Assert.Equal("0", Value(jordan, "accountExpires"));
        Assert.DoesNotContain(Jordan, Values(Row(Staff), "member"));
        Assert.DoesNotContain(Pat, Values(Row(Staff), "member"));
        Assert.Contains(ad.Rows, r => r.Dn == Pat);
        Assert.Contains($@"restore CN=Pat Primary\0ADEL:{patGuid},CN=Deleted Objects,DC=contoso,DC=com -> {Pat}", ad.Log);
        Assert.Equal([
            "Pat Primary was restored from the Recycle Bin.",
            "Pat Primary was removed from Lab Staff again.",
            "Jordan Hall was renamed back to Jordan Reyes.",
            "Jordan Reyes was moved back to Lab.",
            "Jordan Reyes's Account expires was set back to Never.",
            "Jordan Reyes was enabled again.",
            "Jordan Reyes was removed from Lab Staff again.",
            "Jordan Reyes's Job title was cleared.",
        ], said);
    }

    [Fact]
    public async Task Undo_is_refused_when_the_object_changed_since()
    {
        await Connect();
        var department = await Made(
            Permissions.AdChange,
            () => Tools.Edit("jreyes", NewFields with { Department = "Sales" }, None));
        var joined = await Made(Permissions.AdGroups, () => Tools.ChangeGroups("jreyes", [Staff], [], None));
        var moved = await Made(Permissions.AdChange, () => Tools.MoveObject($"CN=PC1,{Lab}", $"OU=People,{Lab}", None));
        var disabled = await Made(Permissions.AdEnable, () => Tools.Enable("jreyes", false, None));

        // someone changes each again in another tool
        Row(Jordan).Values["department"] = ["Sales and marketing"];
        await live.Modify(Staff, [new(LdapChange.Delete, "member", Jordan)], None);
        ad.Rows.Remove(Row($"CN=PC1,OU=People,{Lab}"));
        Row(Jordan).Values["userAccountControl"] = ["512"];
        ad.Log.Clear();

        var overwrites = await Refused(() => Undo(department!));
        var hasLeft = await Refused(() => Undo(joined!));
        var isGone = await Refused(() => Undo(moved!));
        var isEnabled = await Refused(() => Undo(disabled!));

        Assert.Equal("Jordan Reyes's Department was changed again since. Undo would overwrite Sales and marketing.", overwrites.Message);
        Assert.Equal(409, overwrites.Status);
        Assert.Equal("Jordan Reyes was removed from Lab Staff since.", hasLeft.Message);
        Assert.Equal(404, isGone.Status);
        Assert.Equal("Jordan Reyes was enabled again since.", isEnabled.Message);
        Assert.DoesNotContain(ad.Log, line => line.StartsWith("modify", StringComparison.Ordinal));
        Assert.DoesNotContain(ad.Log, line => line.StartsWith("rename", StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_AD_change_answers_with_its_change_and_undo_takes_it_back_from_anywhere()
    {
        await Connect();
        var admin = await App.SignedIn();

        var joined = await admin.PostAsJsonAsync("/api/ad/users/jreyes/groups", new { add = new[] { Staff } }).Json();
        var id = joined.GetProperty("change").Text("id");
        var log = await admin.GetJson("/api/activity/find?kind=accounts");
        var entry = log.Items("entries").First(e => e.Text("change") == id);
        var history = await admin.GetJson($"/api/changes?dn={Uri.EscapeDataString(Jordan)}");
        var undone = await admin.PostAsync($"/api/changes/{id}/undo", null);
        var after = await admin.GetJson($"/api/changes/{id}");
        var again = await admin.PostAsync($"/api/changes/{id}/undo", null);
        var logAfter = await admin.GetJson("/api/activity/find?kind=accounts");

        Assert.True(joined.GetProperty("change").Is("undo"));
        Assert.StartsWith("Changed group membership for jreyes", entry.Text("title"));
        Assert.True(log.GetProperty("changes").GetProperty(id).Is("undo"));
        Assert.Equal(id, history[0].Text("id"));
        Assert.Equal("Member of", history[0].GetProperty("steps")[0].Text("label"));
        Assert.Equal(HttpStatusCode.OK, undone.StatusCode);
        Assert.Equal("Jordan Reyes was removed from Lab Staff again.", (await undone.Json()).Text("said"));

        var rows = (await admin.GetJson("/api/activity/list")).Items("rows");
        var changed = rows.Single(row => row.Text("id") == id);
        Assert.Equal(
            ("undone", "Active Directory", "User", "Jordan Reyes"),
            (changed.Text("state"), changed.Text("category"), changed.Text("type"), changed.Text("target")));
        Assert.DoesNotContain(Jordan, Values(Row(Staff), "member"));
        Assert.False(after.Is("undo"));
        Assert.Equal("admin", after.GetProperty("undone").Text("by"));
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Contains("already undone", await again.Error());

        var undid = logAfter.GetProperty("entries")[0];
        Assert.Equal($"Undid: {entry.Text("title")}", undid.Text("title"));
        Assert.False(logAfter.GetProperty("changes").GetProperty(id).Is("undo"));
        Assert.Equal("admin", logAfter.GetProperty("changes").GetProperty(id).GetProperty("undone").Text("by"));
    }

    [Fact]
    public async Task Undo_takes_the_same_permission_and_Confirm_it_s_you_when_the_change_did()
    {
        await Connect();
        var admin = await App.SignedIn();
        var joined = (await admin.PostAsJsonAsync("/api/ad/users/jreyes/groups", new { add = new[] { Staff } }).Json())
            .GetProperty("change")
            .Text("id");
        var titled = (await admin.PostAsJsonAsync("/api/ad/users/jreyes/edit", new { title = "Tech" }).Json())
            .GetProperty("change")
            .Text("id");
        var help = await admin.AddPersonWith("help1", "ad.view", "ad.change", "activity.view");

        var seen = await help.GetJson($"/api/changes/{joined}");
        var notAllowed = await help.PostAsync($"/api/changes/{joined}/undo", null);
        var unconfirmed = await (await App.SignedIn(confirmed: false)).PostAsync($"/api/changes/{joined}/undo", null);
        var allowed = await help.PostAsync($"/api/changes/{titled}/undo", null);

        Assert.False(seen.Is("undo"));
        Assert.Equal("Undoing this change requires the Change group membership permission.", seen.Text("why"));
        Assert.Equal(HttpStatusCode.Forbidden, notAllowed.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, unconfirmed.StatusCode);
        Assert.True((await unconfirmed.Refusal()).TryGetProperty("confirm", out _));
        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        Assert.Contains(Jordan, Values(Row(Staff), "member"));
        Assert.Null(Value(Row(Jordan), "title"));
    }

    [Fact]
    public async Task A_change_can_be_undone_for_30_days()
    {
        await Connect();
        var admin = await App.SignedIn();
        var id = (await admin.PostAsJsonAsync("/api/ad/users/jreyes/edit", new { title = "Tech" }).Json()).GetProperty("change").Text("id");

        App.Clock.Advance(TimeSpan.FromDays(30.5));
        var late = await (await App.SignedIn()).PostAsync($"/api/changes/{id}/undo", null);
        App.Clock.Advance(TimeSpan.FromDays(1));
        var gone = await (await App.SignedIn()).GetAsync($"/api/changes/{id}");

        Assert.Equal(HttpStatusCode.Conflict, late.StatusCode);
        Assert.Equal("This change is more than 30 days old. Changes can be undone for 30 days.", await late.Error());
        Assert.Equal("Tech", Value(Row(Jordan), "title"));
        Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
    }

    [Fact]
    public async Task Changes_that_cannot_be_undone_say_why_and_get_no_undo()
    {
        await Connect();
        var admin = await App.SignedIn();

        var reset = (await admin.PostAsJsonAsync("/api/ad/users/jreyes/password", new
        {
            password = "New pass 1",
            mustChange = false,
        }).Json()).GetProperty("change");
        var refused = await admin.PostAsync($"/api/changes/{reset.Text("id")}/undo", null);
        var deleted = (await admin.PostAsJsonAsync("/api/ad/users/pat/delete", new { }).Json()).GetProperty("change");

        Assert.False(reset.Is("undo"));
        Assert.Equal("The previous password is not stored, so a password reset cannot be undone.", reset.Text("why"));
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Contains("password reset cannot be undone", await refused.Error());
        Assert.False(deleted.Is("undo"));
        Assert.Contains("Recycle Bin is not enabled", deleted.Text("why"));
    }

    [Fact]
    public async Task Several_are_undone_at_once_newest_first_and_each_is_answered_on_its_own()
    {
        await Connect();
        var admin = await App.SignedIn();
        async Task<string> Change(string path, object body) =>
            (await admin.PostAsJsonAsync(path, body).Json()).GetProperty("change").Text("id");
        var first = await Change("/api/ad/users/jreyes/edit", new { department = "Sales" });
        var second = await Change("/api/ad/users/jreyes/edit", new { department = "Marketing" });
        var joined = await Change("/api/ad/users/jreyes/groups", new { add = new[] { Staff } });
        var reset = await Change("/api/ad/users/jreyes/password", new { password = "New pass 1" });

        var unconfirmed = await (await App.SignedIn(confirmed: false)).PostAsJsonAsync("/api/changes/undo", new { ids = new[] { joined } });
        var answer = await admin.PostAsJsonAsync("/api/changes/undo", new
        {
            ids = new[] { first, second, joined, reset, "nothere" },
        }).Json();
        var results = answer.Items("results").ToDictionary(r => r.Text("id"));

        Assert.Equal(HttpStatusCode.Forbidden, unconfirmed.StatusCode);
        Assert.Equal(3, answer.Number("done"));
        Assert.Equal("3 changes were undone.", answer.Text("said"));
        Assert.True(results[first].Is("ok"));
        Assert.True(results[second].Is("ok"));
        Assert.True(results[joined].Is("ok"));
        Assert.False(results[reset].Is("ok"));
        Assert.Contains("password reset cannot be undone", results[reset].Text("error"));
        Assert.Contains("no longer in the change history", results["nothere"].Text("error"));
        Assert.Null(Value(Row(Jordan), "department"));
        Assert.DoesNotContain(Jordan, Values(Row(Staff), "member"));
    }

    [Fact]
    public async Task The_journal_is_kept_in_the_data_folder_and_read_back()
    {
        await Connect();
        var made = await Made(
            Permissions.AdChange,
            () => Tools.Edit("jreyes", NewFields with { Title = "Tech" }, None));
        Journal.SetUndone(made!.Id, "admin", null);
        var again = new ChangeJournal(
            App.Services.GetRequiredService<DataFolder>(),
            App.Clock,
            NullLogger<ChangeJournal>.Instance);

        var read = again.Find(made.Id);

        Assert.True(File.Exists(Path.Combine(App.Services.GetRequiredService<DataFolder>().Path, "changes.jsonl")));
        Assert.Equal(("Job title", "Tech"), (read!.Steps[0].Label, read.Steps[0].After[0]));
        Assert.Equal("admin", read.UndoneBy);
    }
}
