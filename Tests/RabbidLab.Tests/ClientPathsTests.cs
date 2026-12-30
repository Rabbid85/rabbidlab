using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;

namespace RabbidLab.Tests;

public sealed partial class ClientPathsTests
{
    [Fact]
    public void Every_path_the_client_calls_is_open_to_clients()
    {
        var called = Directory.GetFiles(Path.Combine(Repo.Root, "Src", "Client", "RabbidLab.Client"), "*.cs")
            .SelectMany(file => Called().Matches(File.ReadAllText(file)).Select(match => "/" + match.Groups[1].Value))
            .Distinct()
            .ToList();

        // proves that the search still finds the calls
        Assert.Contains("/api/clients/checkin", called);
        Assert.All(called, path => Assert.True(RabbidLab.Server.SignIn.ForClients(new PathString(path)), path));
    }

    [GeneratedRegex(@"""(api/clients/[a-z/\-]+)")]
    private static partial Regex Called();
}
