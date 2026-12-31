using System.Xml.Linq;

namespace RabbidLab.Tests;

/// <summary>what the client's installer puts on a computer and takes off again, read from Package.wxs and the source</summary>
public sealed class ClientInstallerTests
{
    private static readonly string Client = Path.Combine(ReleaseKeyTests.Root(), "Src", "Client");

    private readonly XDocument package = XDocument.Load(Path.Combine(Client, "Installer", "Package.wxs"));

    private static string Source(string file) => File.ReadAllText(Path.Combine(Client, "RabbidLab.Client", file));

    private XElement Named(string element, string attribute, string value) =>
        Assert.Single(package.Descendants(), item => item.Name.LocalName == element && item.Attribute(attribute)?.Value == value);

    [Fact]
    public void An_uninstall_runs_the_client_as_SYSTEM_to_unblock_everything()
    {
        var action = Named("CustomAction", "Id", "Unblock");
        Assert.Equal("\"[INSTALLFOLDER]RabbidLab-Client.exe\" --leaving", action.Attribute("ExeCommand")?.Value);
        Assert.Equal("deferred", action.Attribute("Execute")?.Value);
        Assert.Equal("no", action.Attribute("Impersonate")?.Value);
        Assert.Equal("ignore", action.Attribute("Return")?.Value);
        Assert.Contains("Argument = \"--leaving\"", Source("Leaving.cs"));
    }

    [Fact]
    public void It_runs_before_the_client_is_gone_and_never_for_an_update()
    {
        var unblock = Named("Custom", "Action", "Unblock");
        Assert.Equal("ForgetInDefender", unblock.Attribute("Before")?.Value);
        Assert.Equal("RemoveFiles", Named("Custom", "Action", "ForgetInDefender").Attribute("Before")?.Value);
        Assert.Equal("REMOVE=\"ALL\" AND NOT UPGRADINGPRODUCTCODE", unblock.Attribute("Condition")?.Value);
    }

    [Fact]
    public void The_guard_service_runs_its_own_file_so_Task_Manager_shows_its_name()
    {
        // Windows Installer runs a service from its component's KeyPath
        var guard = Named("Component", "Id", "Guard");
        var exe = Assert.Single(guard.Elements(), item => item.Attribute("KeyPath")?.Value == "yes");
        var service = Assert.Single(guard.Elements(), item => item.Name.LocalName == "ServiceInstall");
        Assert.EndsWith(@"\RabbidLab-Client-Guard.exe", exe.Attribute("Source")?.Value);
        Assert.Equal("RabbidLabClientGuard", service.Attribute("Name")?.Value);
        Assert.Same(guard, Named("ServiceControl", "Name", "RabbidLabClientGuard").Parent);
        Named("ComponentRef", "Id", "Guard");

        var project = XDocument.Load(Path.Combine(Client, "RabbidLab.Client", "RabbidLab.Client.csproj"));
        var named = Assert.Single(project.Descendants("PropertyGroup"), group => group.Attribute("Condition") is not null);
        Assert.Equal("'$(Guard)' == 'true'", named.Attribute("Condition")?.Value);
        Assert.Equal("RabbidLab-Client-Guard", named.Element("AssemblyName")?.Value);
        Assert.Equal(service.Attribute("DisplayName")?.Value, named.Element("AssemblyTitle")?.Value);
        Assert.Contains("Program = \"RabbidLab-Client-Guard.exe\"", Source("GuardService.cs"));
    }

    [Fact]
    public void Defender_lets_both_files_in_and_forgets_both()
    {
        foreach (var name in new[] { "AllowInDefender", "ForgetInDefender" })
        {
            Assert.Contains("'[#ClientExe]', '[#GuardExe]'", Named("CustomAction", "Id", name).Attribute("ExeCommand")?.Value);
        }
    }

    [Fact]
    public void By_hand_it_does_nothing_while_uninstalling_is_locked()
    {
        var source = Source("Leaving.cs");
        var gate = source.IndexOf("if (!Removal.Allowed)", StringComparison.Ordinal);
        Assert.InRange(gate, 0, source.IndexOf("NetBlock.Leave", StringComparison.Ordinal));
        Assert.Contains("Watch.LetGo", source);
    }
}
