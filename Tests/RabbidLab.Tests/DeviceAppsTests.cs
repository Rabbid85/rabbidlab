using System.Net;
using System.Text.Json;
using RabbidLab.Server;

namespace RabbidLab.Tests;

/// <summary>installing apps, and the packages people add themselves</summary>
public sealed class DeviceAppsTests : DevicesTestsBase
{
    [Fact]
    public async Task Installs_lists_the_apps_with_the_computers_that_have_each_by_its_name_under_Installed_apps()
    {
        var admin = await App.Admin();
        var (id, client) = await App.Join();
        var software = new[]
        {
            new { name = "Microsoft Visual Studio Code", version = "1.146.0" },
            new { name = "Git", version = "2.56.0" },
            new { name = "GitHub Copilot CLI", version = "1.0" },
            new { name = "7-Zip 26.06 (x64)", version = "26.06" },
        };
        await client.PostAsJsonAsync("/api/clients/inventory", new { software }).Ok();

        var apps = await Apps(admin);
        var code = AppOf(apps, "builtin-vscode");
        Assert.Equal("Microsoft.VisualStudioCode", code.Text("winget"));
        Assert.Equal("anthropic.claude-code", Assert.Single(code.Items("extensions")).Text("id"));

        var on = Assert.Single(code.Items("on"));
        Assert.Equal(id, on.Text("id"));
        Assert.Equal("1.146.0", on.Text("version"));
        Assert.Single(AppOf(apps, "builtin-git").Items("on"));
        Assert.Single(AppOf(apps, "builtin-7zip").Items("on"));
        Assert.Empty(AppOf(apps, "builtin-github-cli").Items("on")); // GitHub Copilot CLI isn't GitHub CLI
        Assert.Empty(AppOf(apps, "builtin-chrome").Items("on"));

        await client.PostAsJsonAsync("/api/clients/inventory", new
        {
            software = new[] { new { name = "Google Chrome", version = "157.0" } },
        }).Ok();
        apps = await Apps(admin);
        Assert.Single(AppOf(apps, "builtin-chrome").Items("on"));
        Assert.Empty(AppOf(apps, "builtin-vscode").Items("on"));
    }

    [Fact]
    public async Task An_install_goes_out_as_a_job_with_a_step_for_each_app_and_VS_Code_brings_Claude_Code()
    {
        var admin = await App.Admin();
        var (id, client) = await App.Join();

        await admin.PostAsJsonAsync("/api/devices/run", new
        {
            kind = "install",
            apps = new[] { "builtin-vscode", "builtin-7zip" },
            clients = new[] { id },
        }).Id();

        var job = Assert.Single(await Jobs(admin));
        Assert.Equal("install", job.Text("kind"));
        Assert.Equal("Install Visual Studio Code, 7-Zip", job.Text("title"));

        var steps = Assert.Single(await client.TakeJobs()).Items("steps").Select(s => s.Text("text")).ToList();
        Assert.Equal(2, steps.Count);
        Assert.Contains("$id = 'Microsoft.VisualStudioCode'", steps[0]);
        Assert.Contains("install --id $id --exact --source winget --scope machine --silent", steps[0]);

        // VS Code's own command puts the extension in for each person
        Assert.Contains("$extensions = @('anthropic.claude-code')", steps[0]);
        Assert.Contains("--install-extension $e", steps[0]);
        Assert.Contains("$id = '7zip.7zip'", steps[1]);
        Assert.DoesNotContain("install-extension", steps[1]);
        Assert.DoesNotContain("{{", steps[0]);

        // people can read what runs before they install it
        var script = await admin.GetJson("/api/devices/apps/builtin-vscode/script");
        Assert.Equal(steps[0], script.Text("text"));

        Assert.Equal(
            HttpStatusCode.BadRequest,
            await admin.PostAsJsonAsync("/api/devices/run", new
            {
                kind = "install",
                apps = new[] { "builtin-nothing" },
                clients = new[] { id },
            }).Status());
        Assert.Equal(
            HttpStatusCode.BadRequest,
            await admin.PostAsJsonAsync("/api/devices/run", new { kind = "install", clients = new[] { id } }).Status());
    }

    [Fact]
    public async Task Installing_takes_its_own_right_and_confirming_who_you_are()
    {
        var admin = await App.SignedIn(confirmed: false);
        await admin.LetComputersIn();
        var (id, _) = await App.Join();
        var run = new { kind = "install", apps = new[] { "builtin-vscode" }, clients = new[] { id } };

        Assert.Equal("code", (await admin.PostAsJsonAsync("/api/devices/run", run).Refusal()).Text("confirm")); // MFA is on for everyone

        await admin.Confirm("correct horse");

        var role = await admin.AddRole("Patchers", TestPeople.Everywhere, ["seats.view", "seats.actions", "seats.workflows"]);
        var pat = await admin.AddPerson("pat", role);
        Assert.Equal(HttpStatusCode.Forbidden, await pat.PostAsJsonAsync("/api/devices/run", run).Status());
        Assert.Equal(
            HttpStatusCode.Forbidden,
            await pat.PostAsJsonAsync("/api/devices/apps", new { name = "OBS Studio", winget = "OBSProject.OBSStudio" }).Status());
        Assert.Equal(
            HttpStatusCode.Forbidden,
            await pat.PostAsJsonAsync("/api/devices/workflows", new
            {
                name = "Sneaky",
                on = true,
                when = "online",
                all = true,
                jobs = new[] { await admin.AddJob("VS Code", new { kind = "install", pick = "builtin-vscode" }) },
            }).Status());

        await admin.PostAsJsonAsync($"/api/roles/{role}", new
        {
            name = "Patchers",
            color = "#5FD4A0",
            permissions = new[] { "seats.view", "seats.actions", "seats.workflows", "seats.installs" },
            levels = TestPeople.Everywhere,
        }).Ok();
        await pat.PostAsJsonAsync("/api/devices/run", run).Id();
    }

    [Fact]
    public async Task An_app_added_by_its_winget_ID_is_checked_and_goes_into_the_script_as_a_quoted_string()
    {
        var admin = await App.Admin();
        var (id, client) = await App.Join();

        Assert.Equal(
            HttpStatusCode.BadRequest,
            await admin.PostAsJsonAsync("/api/devices/apps", new
            {
                name = "Bad",
                winget = "Vendor.App'; Remove-Item C:\\ -Recurse",
            }).Status());
        Assert.Equal(
            HttpStatusCode.BadRequest,
            await admin.PostAsJsonAsync("/api/devices/apps", new { name = "Bad", winget = "NoDots" }).Status());
        Assert.Equal(
            HttpStatusCode.BadRequest,
            await admin.PostAsJsonAsync("/api/devices/apps", new { name = "", winget = "Vendor.App" }).Status());

        var again = await admin.PostAsJsonAsync("/api/devices/apps", new { name = "Chrome again", winget = "google.chrome" });
        Assert.Contains("Google Chrome already uses the winget ID", await again.Error());

        var mine = await admin.PostAsJsonAsync("/api/devices/apps", new
        {
            name = "Sam's player",
            winget = "OBSProject.OBSStudio",
            category = "Media",
            shows = "OBS Studio",
        }).Id();
        await client.PostAsJsonAsync("/api/clients/inventory", new { software = new[] { new { name = "OBS Studio 33.0.0" } } }).Ok();
        var listed = AppOf(await Apps(admin), mine);
        Assert.False(listed.Is("builtIn"));
        Assert.Equal("Media", listed.Text("category"));
        Assert.Single(listed.Items("on"));

        await admin.PostAsJsonAsync("/api/devices/run", new { kind = "install", apps = new[] { mine }, clients = new[] { id } }).Id();
        var text = Assert.Single(Assert.Single(await client.TakeJobs()).Items("steps")).Text("text");
        Assert.Contains("$id = 'OBSProject.OBSStudio'", text);
        Assert.Contains("$name = 'Sam''s player'", text);

        // a job uses it, so it can't be deleted from under it
        await admin.AddJob("New computer", new { kind = "install", pick = mine }, new { kind = "install", pick = "builtin-vscode" });
        var held = await admin.PostAsync($"/api/devices/apps/{mine}/delete", null);
        Assert.Equal(HttpStatusCode.BadRequest, held.StatusCode);
        Assert.Contains("New computer", await held.Error());
        Assert.Equal(HttpStatusCode.BadRequest, await admin.PostAsync("/api/devices/apps/builtin-vscode/delete", null).Status());
        Assert.Equal(
            HttpStatusCode.BadRequest,
            await admin.PostAsJsonAsync("/api/devices/apps", new
            {
                id = "builtin-vscode",
                name = "Mine now",
                winget = "Evil.App",
            }).Status());
    }

    [Fact]
    public async Task A_software_group_keeps_its_packages_in_order_and_a_deleted_package_leaves_it()
    {
        var admin = await App.Admin();
        var mine = await admin.PostAsJsonAsync("/api/devices/apps", new { name = "OBS Studio", winget = "OBSProject.OBSStudio" }).Id();
        async Task<List<JsonElement>> Groups() => [.. (await admin.GetJson("/api/devices/swgroups")).EnumerateArray()];
        static List<string> Order(JsonElement group) => group.Texts("apps");

        Assert.Equal(
            HttpStatusCode.BadRequest,
            await admin.PostAsJsonAsync("/api/devices/swgroups", new { name = "", apps = new[] { "builtin-7zip" } }).Status());
        Assert.Equal(
            HttpStatusCode.BadRequest,
            await admin.PostAsJsonAsync("/api/devices/swgroups", new { name = "Help desk", apps = Array.Empty<string>() }).Status());
        Assert.Equal(
            HttpStatusCode.BadRequest,
            await admin.PostAsJsonAsync("/api/devices/swgroups", new
            {
                name = "Help desk",
                apps = new[] { "builtin-7zip", "nothing-here" },
            }).Status());
        Assert.Equal(
            HttpStatusCode.BadRequest,
            await admin.PostAsJsonAsync("/api/devices/swgroups", new
            {
                name = "Too many",
                apps = BuiltInApps.All.Take(21).Select(a => a.Id),
            }).Status());

        // the order stays as given, once each
        var help = await admin.PostAsJsonAsync("/api/devices/swgroups", new
        {
            name = "Help desk",
            about = "Tools for the help desk.",
            apps = new[] { "builtin-putty", mine, "builtin-7zip", "builtin-putty" },
        }).Id();
        var same = await admin.PostAsJsonAsync("/api/devices/swgroups", new { name = "help DESK", apps = new[] { "builtin-7zip" } });
        Assert.Contains("already exists", await same.Error());

        var group = Assert.Single(await Groups());
        Assert.Equal(new[] { "builtin-putty", mine, "builtin-7zip" }, Order(group));
        Assert.Equal("Tools for the help desk.", group.Text("about"));

        await admin.PostAsJsonAsync("/api/devices/swgroups", new
        {
            id = help,
            name = "Help desk",
            apps = new[] { "builtin-7zip", "builtin-putty", mine },
        }).Id();
        Assert.Equal(new[] { "builtin-7zip", "builtin-putty", mine }, Order(Assert.Single(await Groups())));

        await admin.PostAsync($"/api/devices/apps/{mine}/delete", null).Ok();
        Assert.Equal(new[] { "builtin-7zip", "builtin-putty" }, Order(Assert.Single(await Groups())));

        await admin.PostAsync($"/api/devices/swgroups/{help}/delete", null).Ok();
        Assert.Empty(await Groups());
        Assert.Equal(HttpStatusCode.NotFound, await admin.PostAsync($"/api/devices/swgroups/{help}/delete", null).Status());
        Assert.Contains(await Apps(admin), a => a.Text("id") == "builtin-putty");

        var role = await admin.AddRole("Viewers", TestPeople.Everywhere, ["seats.view"]);
        var viv = await admin.AddPerson("viv", role);
        Assert.Equal(HttpStatusCode.Forbidden, await viv.GetAsync("/api/devices/swgroups").Status());
        Assert.Equal(
            HttpStatusCode.Forbidden,
            await viv.PostAsJsonAsync("/api/devices/swgroups", new { name = "Mine", apps = new[] { "builtin-7zip" } }).Status());
    }

    [Fact]
    public async Task An_MSI_package_on_a_share_is_checked_and_its_install_script_copies_runs_and_detects_it()
    {
        var admin = await App.Admin();
        var (id, client) = await App.Join();
        const string code = "{0DC51760-4FB7-41F3-8967-D3DEC9D320EB}";
        object Msi(string path, string? product = code) => new
        {
            name = "FortiClient VPN",
            type = "msi",
            path,
            version = "7.4.1",
            switches = "/qn /norestart TRANSFORMS=Company.mst",
            detect = product is null ? null : new { type = "product", value = product },
            files = new[] { @"\\FS01\Software\FortiClient\Company.mst" },
            steps = new object[]
            {
                new { when = "before", type = "command", text = "taskkill /im FortiClient.exe /f" },
                new { when = "after", type = "powershell", text = "Write-Output 'done'\nexit 0" },
            },
        };

        var refused = new[]
        {
            Msi(@"C:\Installers\FortiClientVPN.msi"),
            Msi(@"\\FS01\Software\FortiClient\FortiClientVPN.exe"),
            Msi(@"\\FS01\Software\FortiClient\FortiClientVPN.msi", "not-a-code"),
        };
        foreach (var form in refused)
        {
            Assert.Equal(HttpStatusCode.BadRequest, await admin.PostAsJsonAsync("/api/devices/apps", form).Status());
        }

        Assert.Equal(
            HttpStatusCode.BadRequest,
            await admin.PostAsJsonAsync("/api/devices/apps", new
            {
                name = "Bad",
                type = "msi",
                path = @"\\FS01\Software\a.msi",
                detect = new { type = "product", value = code },
                switches = "/qn\r\ndel C:\\",
            }).Status());
        Assert.Equal(
            HttpStatusCode.BadRequest,
            await admin.PostAsJsonAsync("/api/devices/apps", new { name = "Bad", type = "zip", path = @"\\FS01\Software\a.zip" }).Status());

        var forti = await admin.PostAsJsonAsync("/api/devices/apps", Msi(@"\\FS01\Software\FortiClient\FortiClientVPN.msi")).Id();
        var listed = AppOf(await Apps(admin), forti);
        Assert.Equal("msi", listed.Text("type"));
        Assert.Equal($"msiexec /x {code} /qn", listed.Text("uninstall")); // made from the product code
        Assert.Equal("msiexec /i \"FortiClientVPN.msi\" /qn /norestart TRANSFORMS=Company.mst", listed.Text("commandLine"));
        Assert.Equal(new[] { 0, 3010, 1641 }, listed.Items("codes").Select(c => c.GetInt32()));

        await admin.PostAsJsonAsync("/api/devices/run", new { kind = "install", apps = new[] { forti }, clients = new[] { id } }).Id();
        var step = Assert.Single(Assert.Single(await client.TakeJobs()).Items("steps"));
        var text = step.Text("text");
        Assert.Equal(DeviceApps.UsualTimeLimit, step.Number("minutes"));
        Assert.Contains(@"$source = '\\FS01\Software\FortiClient\FortiClientVPN.msi'", text);
        Assert.Contains(@"$files = @('\\FS01\Software\FortiClient\Company.mst')", text);
        Assert.Contains($"(Join-Path $root '{code}')", text); // detected by the product code under Uninstall
        Assert.Contains("'taskkill /im FortiClient.exe /f'", text);
        Assert.Contains("'msiexec /i \"FortiClientVPN.msi\" /qn /norestart TRANSFORMS=Company.mst'", text);
        Assert.Contains("$codes = @(0, 3010, 1641)", text);
        Assert.True(text.IndexOf("taskkill", StringComparison.Ordinal) < text.IndexOf("Installing $name", StringComparison.Ordinal));

        // the PowerShell step comes after
        Assert.True(text.IndexOf("step2.ps1", StringComparison.Ordinal) > text.IndexOf("Installing $name", StringComparison.Ordinal));

        // a winget package keeps nothing that only a package on a share has
        await admin.PostAsJsonAsync("/api/devices/apps", new
        {
            id = forti,
            name = "FortiClient VPN",
            type = "winget",
            winget = "Fortinet.FortiClientVPN",
        }).Id();
        listed = AppOf(await Apps(admin), forti);
        Assert.Equal(JsonValueKind.Null, listed.GetProperty("path").ValueKind);
        Assert.Empty(listed.Items("steps"));
    }

    [Fact]
    public async Task An_EXE_or_script_package_needs_a_detection_rule_and_the_right_to_edit_scripts()
    {
        var admin = await App.Admin();
        object Exe(object? detect) => new
        {
            name = "7-Zip 24.09",
            type = "exe",
            path = @"\\FS01\Software\7-Zip\7z2409-x64.exe",
            framework = "nsis",
            switches = "/S",
            detect,
            restart = "never",
        };
        Assert.Equal(HttpStatusCode.BadRequest, await admin.PostAsJsonAsync("/api/devices/apps", Exe(null)).Status());
        Assert.Equal(
            HttpStatusCode.BadRequest,
            await admin.PostAsJsonAsync("/api/devices/apps", Exe(new { type = "file", value = "7z.exe" })).Status());
        Assert.Equal(
            HttpStatusCode.BadRequest,
            await admin.PostAsJsonAsync("/api/devices/apps", Exe(new
            {
                type = "file",
                value = @"%ProgramFiles%\7-Zip\7z.exe",
                version = "24.x",
            })).Status());

        var seven = await admin.PostAsJsonAsync("/api/devices/apps", Exe(new
        {
            type = "file",
            value = @"%ProgramFiles%\7-Zip\7z.exe",
            version = "24.9",
        })).Id();
        var script = (await admin.GetJson($"/api/devices/apps/{seven}/script")).Text("text");
        Assert.Contains("[version]'24.9.0.0'", script);
        Assert.Contains("'\"7z2409-x64.exe\" /S'", script);
        Assert.Contains("The restart behavior is Never restart", script);
        Assert.Equal(
            HttpStatusCode.BadRequest,
            await admin.PostAsJsonAsync("/api/devices/apps", new
            {
                name = "Wallpaper",
                type = "script",
                path = @"\\FS01\Software\Set-Wallpaper.ps1",
                detect = new { type = "registry", value = @"HKCU\Software\Contoso" },
            }).Status());

        await admin.PostAsJsonAsync("/api/devices/apps", new
        {
            name = "Wallpaper",
            type = "script",
            path = @"\\FS01\Software\Set-Wallpaper.ps1",
            detect = new { type = "registry", value = @"HKLM\SOFTWARE\Contoso\Wallpaper" },
        }).Id();

        // without Edit scripts, winget packages are fine but command lines of their own aren't
        var role = await admin.AddRole("Installers", TestPeople.Everywhere, ["seats.view", "seats.installs"]);
        var ina = await admin.AddPerson("ina", role);
        Assert.Equal(
            HttpStatusCode.Forbidden,
            await ina.PostAsJsonAsync("/api/devices/apps", Exe(new { type = "file", value = @"C:\x.exe" })).Status());
        Assert.Equal(
            HttpStatusCode.Forbidden,
            await ina.PostAsJsonAsync("/api/devices/apps", new
            {
                id = seven,
                name = "7-Zip 24.09",
                type = "winget",
                winget = "7zip.7zip.Mine",
            }).Status());
        Assert.Equal(
            HttpStatusCode.Forbidden,
            await ina.PostAsJsonAsync("/api/devices/apps/read", new { path = @"\\FS01\Software\a.msi" }).Status());

        await ina.PostAsJsonAsync("/api/devices/apps", new { name = "OBS Studio", winget = "OBSProject.OBSStudio" }).Id();
    }
}
