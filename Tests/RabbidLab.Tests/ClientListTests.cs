using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed class ClientListTests : IDisposable
{
    private readonly string data = Path.Combine(Path.GetTempPath(), "rabbidlab-clientlist-" + Guid.NewGuid().ToString("N"));
    private readonly TestApp app;
    private readonly Clients clients;

    public ClientListTests()
    {
        Directory.CreateDirectory(data);
        app = new TestApp(data);
        clients = app.Services.GetRequiredService<Clients>();
    }

    public void Dispose()
    {
        app.Dispose();
        Directory.Delete(data, recursive: true);
    }

    [Fact]
    public void A_computer_turned_away_because_the_list_is_full_keeps_its_place()
    {
        clients.SetApprove(false);
        var approved = clients.Join(Pc("PC-1"));
        clients.SetApprove(true);
        for (var i = 0; i < Clients.MaxWaiting; i++)
        {
            clients.Join(Pc($"NEW-{i}"));
        }

        var again = clients.Join(Pc("PC-1"));

        Assert.Null(again.Client);
        Assert.Contains("pending approval", again.Problem);
        Assert.NotNull(clients.Verify(approved.Client!.Id, approved.Secret!));
    }

    [Fact]
    public void A_waiting_computer_can_ask_again_when_the_list_is_full()
    {
        clients.SetApprove(true);
        for (var i = 0; i < Clients.MaxWaiting; i++)
        {
            clients.Join(Pc($"NEW-{i}"));
        }

        var again = clients.Join(Pc("NEW-7"));

        Assert.True(again.Again);
        Assert.Equal(Clients.MaxWaiting, clients.All().Count);
    }

    [Fact]
    public void The_servers_own_client_is_not_rejected_any_more_once_it_joins_as_itself()
    {
        clients.SetApprove(true);
        var first = clients.Join(Pc("SERVER"));
        clients.Reject(first.Client!.Id, "anna");

        var self = clients.Join(Pc("SERVER"), isThisServer: true);

        Assert.NotNull(self.Client!.Approved);
        Assert.Null(self.Client.Rejected);
    }

    [Fact]
    public void A_check_in_says_when_a_computer_took_another_ones_name()
    {
        clients.SetApprove(false);
        var one = clients.Join(Pc("PC-1"));
        clients.Join(Pc("PC-2"));

        var renamed = clients.CheckIn(one.Client!.Id, one.Secret!, new CheckInForm("PC-2", null, null, null), null)!;
        var same = clients.CheckIn(one.Client.Id, one.Secret!, new CheckInForm("pc-2", null, null, null), null)!;

        Assert.Equal("PC-1", renamed.OldName);
        Assert.True(renamed.NameTaken);
        Assert.Null(same.OldName);
    }

    private static JoiningComputer Pc(string name) => new(name, "Windows 11 Pro", "1.1.597", "192.0.2.10");
}
