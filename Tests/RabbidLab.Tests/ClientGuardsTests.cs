using System.Text.RegularExpressions;

namespace RabbidLab.Tests;

public sealed partial class ClientGuardsTests
{
    private static string ClientPath(params string[] parts)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "RabbidLab.slnx")))
        {
            dir = dir.Parent;
        }

        var root = dir?.FullName ?? throw new InvalidOperationException("Can't find the repository.");
        return Path.Combine(new[] { root, "Src", "Client" }.Concat(parts).ToArray());
    }

    private static string Client(params string[] parts) => File.ReadAllText(ClientPath(parts));

    [Fact]
    public void The_installer_sets_no_permissions_on_the_data_folder()
    {
        // Permissions set on a path are set on wherever a link planted at that path leads: the service makes the folder.
        var wxs = Client("Installer", "Package.wxs");
        Assert.DoesNotContain("<PermissionEx", wxs);
        Assert.DoesNotContain("<CreateFolder", wxs);
    }

    [Fact]
    public void The_windows_never_name_the_server()
    {
        // Whoever sits at a managed computer isn't told where its server is.
        var folder = ClientPath("RabbidLab.Client");
        var windows = Directory.GetFiles(folder, "*Window*.cs")
            .Concat(new[] { "Connect.cs", "Tray.cs", "Toast.cs", "StatusText.cs", "ComputerFacts.cs" }.Select(
                name => Path.Combine(folder, name)))
            .ToList();
        Assert.True(windows.Count > 10);

        foreach (var file in windows)
        {
            Assert.False(Named().IsMatch(File.ReadAllText(file)), $"{Path.GetFileName(file)} puts the server's address in what it shows.");
        }
    }

    [Fact]
    public void What_only_the_service_reads_is_kept_where_only_it_can()
    {
        // The errors it has to tell, Group Policy's results and the installer's log aren't for everyone signed in.
        var all = string.Concat(new[] { "Problems.cs", "GroupPolicy.cs", "Updater.cs" }.Select(f => Client("RabbidLab.Client", f)));
        Assert.DoesNotMatch(Open(), all);
        Assert.Contains("Folder.Kept(\"problems.json\")", all);
        Assert.Contains("Folder.Kept(\"update.log\")", all);
    }

    [Fact]
    public void The_pipe_hangs_up_on_silence_and_the_tray_checks_whose_it_is()
    {
        // four silent programs would use up every pipe
        Assert.Contains("new Timer(_ => HangUp(pipe)", Client("RabbidLab.Client", "Pipe.Service.cs"));

        // a pipe another program made first is told nothing
        Assert.Contains("if (IsOurService(pipe) && Exchange(pipe, ask, wait)", Client("RabbidLab.Client", "Pipe.cs"));
    }

    [Fact]
    public void No_update_starts_without_a_way_back()
    {
        var updater = Client("RabbidLab.Client", "Updater.cs");
        var keep = updater.IndexOf("Rollback.Prepare(", StringComparison.Ordinal);
        var install = updater.IndexOf(" Install(msi);", StringComparison.Ordinal);
        Assert.True(keep > 0 && install > keep, "The running client has to be kept before Windows Installer starts.");
        Assert.Single(Regex.Matches(updater, "WindowsTool\\.StartInstaller\\("));

        var service = Client("RabbidLab.Client", "ClientService.cs");
        var checkIn = service.IndexOf("await agent.Round(", StringComparison.Ordinal);
        var confirm = service.IndexOf("Rollback.Confirm(status)", StringComparison.Ordinal);
        Assert.True(checkIn > 0 && confirm > checkIn, "An update is confirmed only after a check-in.");

        // it has this computer's secret in it
        Assert.Contains("Folder.Kept(\"identity.previous\")", Client("RabbidLab.Client", "Rollback.cs"));
    }

    [Fact]
    public void The_installer_refuses_REINSTALL_when_it_is_not_the_one_installed()
    {
        // The same client version is built again for each release. REINSTALL with another build of it removes the client and installs nothing.
        Assert.Contains("Condition=\"Installed OR NOT REINSTALL\"", Client("Installer", "Package.wxs"));
        Assert.Contains("installed == Removal.ProductCode(msi)", Client("RabbidLab.Client", "Updater.cs"));
    }

    [Fact]
    public void The_client_has_a_version_of_its_own_that_the_build_checks()
    {
        // The release the client last changed in, so never newer than this one.
        Assert.True(Version.Parse(RabbidLab.Server.Product.ClientVersion) <= Version.Parse(RabbidLab.Server.Product.Version));

        var build = File.ReadAllText(ClientPath("..", "..", "Installer", "build.ps1"));
        Assert.True(
            build.IndexOf("check-client-version.ps1", StringComparison.Ordinal) is var check
                && check > 0
                && check < build.IndexOf("dotnet restore", StringComparison.Ordinal),
            "The client's version has to be checked before anything is built.");
        Assert.DoesNotMatch(@"RabbidLab\.Client\.(csproj|Installer\.wixproj)'\) [^\n]*-p:Version=\$version", build);
    }

    [Fact]
    public void Every_build_checks_that_its_client_can_check_in()
    {
        var build = File.ReadAllText(ClientPath("..", "..", "Installer", "build.ps1"));
        var (check, package) = (
            build.IndexOf("check-client.ps1", StringComparison.Ordinal),
            build.IndexOf("CreateFromDirectory($publish", StringComparison.Ordinal));
        Assert.True(check > 0 && check < package, "The client has to check in with the server before the installer is made.");
    }

    [Fact]
    public void The_client_connects_only_over_https()
    {
        // Over http there is no certificate to tell the server by, and its scripts run here as SYSTEM.
        var connect = Client("RabbidLab.Client", "Connect.cs");
        Assert.DoesNotContain("address.Scheme != \"http\"", connect);
        Assert.Contains("address.Scheme != \"https\"", connect);
        Assert.Contains("if (settings.Server is not null && !Https(settings.Server))", Client("RabbidLab.Client", "Settings.cs"));
        Assert.Contains("if (settings.Plain is not null)", Client("RabbidLab.Client", "Agent.cs"));
    }

    [Fact]
    public void No_link_or_web_page_can_start_the_client()
    {
        // As Datto's agent: the installer knows its server, and nothing a web page can open hands the client one.
        Assert.DoesNotContain("URL Protocol", Client("Installer", "Package.wxs"));
        Assert.DoesNotContain("rabbidlab:", Client("RabbidLab.Client", "Program.cs"));
        Assert.DoesNotContain("Parse(", Client("RabbidLab.Client", "Connect.cs"));
        Assert.DoesNotContain("click Connect this computer", Client("RabbidLab.Client", "Agent.cs"));
    }

    [Fact]
    public void The_installer_from_the_console_knows_its_server_and_never_moves_a_connected_computer()
    {
        // The installer leaves its own file name; the service takes a server from it only where there is none.
        Assert.Contains("Name=\"Package\" Type=\"string\" Value=\"[OriginalDatabase]\"", Client("Installer", "Package.wxs"));
        Assert.Contains("if (Settings.Adopt())", Client("RabbidLab.Client", "ClientService.cs"));

        var settings = Client("RabbidLab.Client", "Settings.cs");
        Assert.Contains(
            "var hasServer = Text(installed, ServerValue) is not null || (policy is not null && Text(policy, ServerValue) is not null);",
            settings);
        Assert.Contains("if (hasServer || FromName(package) is not { } named)", settings);

        // The server's download name must be one the client can parse: the same pattern, taken from the client's source.
        var pattern = new Regex(NamedIn().Match(settings).Groups[1].Value);
        var key = new string('A', 62) + "1F";

        // as a browser names a second download
        var match = pattern.Match(
            RabbidLab.Server.ClientFiles
                .DownloadName("1.1.439", "https", new Microsoft.AspNetCore.Http.HostString("RabbidLab.contoso.com", 8421), key)
                .Replace(".msi", " (1).msi"));
        Assert.True(match.Success);
        Assert.Equal(("rabbidlab.contoso.com", "8421", key), (match.Groups[1].Value, match.Groups[2].Value, match.Groups[3].Value));

        // The usual port is written too, and a server with no key of its own (behind a proxy) gives none.
        match = pattern.Match(RabbidLab.Server.ClientFiles.DownloadName(
            "1.1.439", "https", new Microsoft.AspNetCore.Http.HostString("lab.example.com"), null));
        Assert.Equal(("lab.example.com", "443", false), (match.Groups[1].Value, match.Groups[2].Value, match.Groups[3].Success));

        // Never over http, and never an address that can't be a file name: those get the plain name with no server in it.
        Assert.Equal(
            "RabbidLab-Client-1.1.439.msi",
            RabbidLab.Server.ClientFiles.DownloadName(
                "1.1.439",
                "http",
                new Microsoft.AspNetCore.Http.HostString("lab.example.com", 8420),
                key));
        Assert.Equal(
            "RabbidLab-Client-1.1.439.msi",
            RabbidLab.Server.ClientFiles.DownloadName("1.1.439", "https", new Microsoft.AspNetCore.Http.HostString("[::1]", 8421), key));
        Assert.DoesNotMatch(pattern, "RabbidLab-Client-1.1.439.msi");

        // A fingerprint that is not whole names no server at all.
        Assert.DoesNotMatch(pattern, "RabbidLab-Client-1.1.439@lab.example.com@8421@ABCDEF.msi");
    }

    [GeneratedRegex("public const string Named = @\"([^\"]+)\";")]
    private static partial Regex NamedIn();

    [Fact]
    public void The_client_that_ships_reads_nothing_from_the_environment()
    {
        // Its folder and server come only from the installer and Group Policy. The override variables are for debug builds only.
        foreach (var file in Directory.GetFiles(Path.GetDirectoryName(ClientPath("RabbidLab.Client", "Settings.cs"))!, "*.cs"))
        {
            var debug = false;
            foreach (var line in File.ReadLines(file))
            {
                var code = line.Trim();
                if (code.StartsWith("#if DEBUG"))
                {
                    debug = true;
                }
                else if (code.StartsWith("#else") || code.StartsWith("#endif"))
                {
                    debug = false;
                }
                else if (code.Contains("GetEnvironmentVariable("))
                {
                    Assert.True(debug, $"{Path.GetFileName(file)} reads the environment in a release build: {code}");
                }
            }
        }
    }

    [Fact]
    public void Scripts_left_behind_are_deleted_when_the_service_starts()
    {
        Assert.Contains("Jobs.Sweep();", Client("RabbidLab.Client", "ClientService.cs"));
    }

    [GeneratedRegex(@"\{(now|s|status)\.(Server|PolicyServer|Host|ServerVersion)\}|\{held\}|LockedNote\(")]
    private static partial Regex Named();

    [GeneratedRegex(@"Folder\.File\(""(problems\.json|update\.log)""\)|Path\.Combine\(Folder\.Data, \$""gp-")]
    private static partial Regex Open();
}
