using System.Xml.Linq;

namespace RabbidLab.Tests;

/// <summary>nothing the client blocked may stay blocked once it's uninstalled, read from its installer and its source</summary>
public sealed class ClientUninstallTests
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
    public void By_hand_it_does_nothing_while_uninstalling_is_locked()
    {
        var source = Source("Leaving.cs");
        var gate = source.IndexOf("if (!Removal.Allowed)", StringComparison.Ordinal);
        Assert.InRange(gate, 0, source.IndexOf("NetBlock.Leave", StringComparison.Ordinal));
        Assert.Contains("Watch.LetGo", source);
    }
}
