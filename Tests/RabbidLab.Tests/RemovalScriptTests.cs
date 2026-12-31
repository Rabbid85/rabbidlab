namespace RabbidLab.Tests;

/// <summary>Remove-RabbidLabClient.ps1 undoes what the client did, so both have to use the same names</summary>
public sealed class RemovalScriptTests
{
    [Theory]
    [InlineData("RollbackTask.cs", "Rabbid Lab Client Rollback")]
    [InlineData("Watch.cs", "watch-blocked.json")]
    [InlineData("Folder.cs", "Rabbid Lab Client")]
    [InlineData("PreviousClient.cs", "Previous")]
    [InlineData("GuardService.cs", "RabbidLabClientGuard")]
    [InlineData("GuardService.cs", "RabbidLab-Client-Guard")]
    [InlineData("NetworkFilter.cs", "b0b2a6f4-52c1-4d0e-9c7e-5a1f3c8d7e11")]
    public void The_removal_script_uses_the_names_of_the_client(string file, string name)
    {
        var root = ReleaseKeyTests.Root();
        var client = File.ReadAllText(Path.Combine(root, "Src", "Client", "RabbidLab.Client", file));
        var script = File.ReadAllText(Path.Combine(root, "Tools", "Remove-RabbidLabClient.ps1"));

        Assert.Contains(name, client);
        Assert.Contains(name, script);
    }
}
