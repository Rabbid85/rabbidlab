using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

/// <summary>Which computers get a new client, and when: three first, the rest a day later, servers last, and nobody else once it goes wrong.</summary>
public sealed class ClientRolloutTests : IDisposable
{
    private const string Old = "1.0.0", Windows = "Windows 11 Pro", Server = "Windows Server 2022";
    private readonly string data = Path.Combine(Path.GetTempPath(), "rabbidlab-tests-" + Guid.NewGuid().ToString("N"));
    private readonly TestApp app;
    private readonly Clients clients;
    private readonly Dictionary<string, (string Id, string Secret)> keys = [];

    private static string New => Product.ClientVersion;
    private ClientRollout Rollout => app.Services.GetRequiredService<ClientRollout>();

    public ClientRolloutTests()
    {
        app = new TestApp(data);
        clients = app.Services.GetRequiredService<Clients>();
        _ = Rollout;
    }

    public void Dispose()
    {
        app.Dispose();
        Directory.Delete(data, recursive: true);
    }

    private void Add(string os, bool dc, params string[] names)
    {
        foreach (var name in names)
        {
            var (c, secret, _, _) = clients.Join(new JoiningComputer(name, os, Old, "192.0.2.10"));
            clients.Approve(c!.Id, "anna");
            clients.CheckIn(c.Id, secret!, new CheckInForm(name, null, Old, null, Dc: dc), null);
            keys[name] = (c.Id, secret!);
        }
    }

    // A check-in with this version, and the version the server names to it.
    private string? Told(string name, string version = Old, string? failed = null) => Told(name, version, failed, out _);

    private string? Told(string name, string version, string? failed, out int? missing)
    {
        var (id, secret) = keys[name];
        var c = clients.CheckIn(id, secret, new CheckInForm(name, null, version, null), null)!.Client;
        return Rollout.VersionFor(c, failed, out missing);
    }

    private string? View(string name) => Rollout.View()(clients.Find(keys[name].Id)!);

    private void Later(TimeSpan by) => app.Clock.Advance(by);

    // These computers take the new client and keep checking in with it.
    private void Works(params string[] names)
    {
        foreach (var name in names)
        {
            Assert.Equal(New, Told(name));
            Assert.Equal(New, Told(name, New));
        }
        Later(ClientRollout.SteadyAfter);
        foreach (var name in names)
        {
            Told(name, New);
        }
    }

    [Fact]
    public void Three_workstations_go_first_the_rest_a_day_later_and_servers_a_day_after_that()
    {
        Add(Server, false, "FILE-01", "FILE-02");
        Add(Windows, false, "PC-1", "PC-2", "PC-3", "PC-4", "PC-5");

        Assert.Equal(Old, Told("FILE-01"));
        Works("PC-1", "PC-2", "PC-3");
        Assert.Equal(Old, Told("PC-4"));
        Assert.Equal(ClientRollout.Turn, View("PC-4"));

        Later(TimeSpan.FromHours(23));
        Assert.Equal(Old, Told("PC-4"));
        Later(TimeSpan.FromHours(1));
        Assert.Equal(New, Told("PC-4"));
        Assert.Equal(New, Told("PC-5"));
        Assert.Equal(ClientRollout.Updating, View("PC-5"));
        Assert.Equal(Old, Told("FILE-01"));
        Told("PC-4", New);
        Told("PC-5", New);

        Later(ClientRollout.Rest);
        Assert.Equal(New, Told("FILE-01"));
        Assert.Equal(New, Told("FILE-02"));
    }

    [Fact]
    public void One_that_goes_back_stops_it_for_everyone_who_has_not_got_it()
    {
        Add(Windows, false, "PC-1", "PC-2", "PC-3", "PC-4");
        Assert.Equal(New, Told("PC-1"));
        Assert.Equal(New, Told("PC-2"));

        Assert.Equal(Old, Told("PC-1", Old, failed: New));

        Assert.Equal(Old, Told("PC-2")); // offered, not installed yet: taken back
        Assert.Equal(Old, Told("PC-3"));
        Later(TimeSpan.FromDays(30));
        Assert.Equal(Old, Told("PC-4"));
        Assert.Equal(ClientRollout.Back, View("PC-1"));
        Assert.Equal(ClientRollout.Stopped, View("PC-4"));
    }

    [Fact]
    public void An_older_client_that_cannot_say_it_went_back_stops_it_too()
    {
        Add(Windows, false, "PC-1", "PC-2", "PC-3", "PC-4");
        Told("PC-1");
        Told("PC-1", New);

        Assert.Equal(Old, Told("PC-1"));
        Assert.Equal(Old, Told("PC-2"));
    }

    [Fact]
    public void Going_back_from_an_earlier_version_stops_nothing()
    {
        Add(Windows, false, "PC-1", "PC-2");

        Assert.Equal(New, Told("PC-1", Old, failed: "1.0.1"));
        Assert.Equal(New, Told("PC-2"));
    }

    [Fact]
    public void Two_of_the_first_that_do_not_return_stop_it_until_they_do()
    {
        Add(Windows, false, "PC-1", "PC-2", "PC-3", "PC-4", "PC-5", "PC-6");
        Told("PC-1");
        Told("PC-2");
        Later(ClientRollout.Late);

        Assert.Equal(Old, Told("PC-3", Old, null, out var missing));
        Assert.Equal(2, missing);
        Told("PC-4", Old, null, out missing);
        Assert.Null(missing); // said once
        Assert.Equal(ClientRollout.Missing, View("PC-1"));

        Told("PC-1", New);
        Assert.Equal(New, Told("PC-3"));
    }

    [Fact]
    public void One_that_is_switched_off_makes_room_for_another()
    {
        Add(Windows, false, "PC-1", "PC-2", "PC-3", "PC-4", "PC-5");
        Told("PC-1");
        Told("PC-2");
        Told("PC-3");
        Assert.Equal(Old, Told("PC-4"));
        Told("PC-2", New);
        Told("PC-3", New);

        Later(ClientRollout.Late);

        Assert.Equal(New, Told("PC-4"));
        Assert.Equal(Old, Told("PC-5"));
    }

    [Fact]
    public void A_client_that_checks_in_once_and_then_dies_does_not_reach_everyone()
    {
        string[] names = [.. Enumerable.Range(1, 30).Select(i => $"PC-{i:00}")];
        Add(Windows, false, names);
        var got = new HashSet<string>();
        for (var hour = 0; hour < 24 * 7; hour++)
        {
            foreach (var name in names.Where(n => !got.Contains(n)))
            {
                if (Told(name) == New)
                {
                    Told(name, New);
                    got.Add(name);
                }
            }
            Later(TimeSpan.FromHours(1));
        }

        Assert.InRange(got.Count, 3, 6);
    }

    [Fact]
    public void A_company_with_only_servers_starts_with_one_and_domain_controllers_go_one_at_a_time()
    {
        Add(Server, true, "DC-01", "DC-02");
        Add(Server, false, "FILE-01", "FILE-02");
        Assert.Equal(Old, Told("DC-01"));
        Works("FILE-01");
        Assert.Equal(Old, Told("FILE-02"));

        Later(ClientRollout.Rest + ClientRollout.Rest);
        Assert.Equal(New, Told("FILE-02"));
        Told("FILE-02", New);
        Assert.Equal(New, Told("DC-01"));
        Assert.Equal(Old, Told("DC-02"));
        Told("DC-01", New);
        Assert.Equal(Old, Told("DC-02"));
        Later(ClientRollout.SteadyAfter);
        Told("DC-01", New);
        Assert.Equal(New, Told("DC-02"));
    }

    [Fact]
    public void Update_the_client_goes_ahead_even_when_it_is_stopped()
    {
        Add(Windows, false, "PC-1", "PC-2", "PC-3");
        Told("PC-1");
        Told("PC-1", Old, failed: New);
        Assert.Equal(Old, Told("PC-2"));

        Rollout.Ask([clients.Find(keys["PC-2"].Id)!, clients.Find(keys["PC-1"].Id)!]);

        Assert.Equal(New, Told("PC-2"));
        Assert.Equal(New, Told("PC-1", Old, failed: New));
        Assert.Equal(Old, Told("PC-3"));

        // The one that went back works on the second try, so the others get it again.
        Told("PC-1", New);
        Later(ClientRollout.SteadyAfter);
        Told("PC-1", New);
        Assert.Equal(New, Told("PC-3"));
    }

    [Fact]
    public void At_most_ten_update_at_the_same_time_in_a_small_company()
    {
        string[] names = [.. Enumerable.Range(1, 20).Select(i => $"PC-{i:00}")];
        Add(Windows, false, names);
        Works("PC-01", "PC-02", "PC-03");
        Later(ClientRollout.Rest);

        Assert.Equal(10, names.Skip(3).Count(n => Told(n) == New));
        Told("PC-04", New);
        Assert.Equal(Old, Told("PC-20"));
        Later(ClientRollout.SteadyAfter);
        Told("PC-04", New);
        Assert.Equal(New, Told("PC-20"));
    }

    [Fact]
    public void A_computer_waiting_for_approval_never_goes_first()
    {
        var (c, _, _, _) = clients.Join(new JoiningComputer("PC-1", Windows, Old, "192.0.2.10"));

        Assert.Equal(Old, Rollout.VersionFor(c!, null, out _));
    }

    [Fact]
    public void A_client_that_keeps_joining_and_never_checks_in_is_listed_once()
    {
        clients.SetApprove(false);
        var (works, secret, _, _) = clients.Join(new JoiningComputer("PC-1", Windows, Old, "192.0.2.10"));
        clients.CheckIn(works!.Id, secret!, new CheckInForm("PC-1", null, Old, null), null);
        for (var i = 0; i < 5; i++)
        {
            clients.Join(new JoiningComputer("PC-1", Windows, New, "192.0.2.10"));
        }

        Assert.Equal(2, clients.All().Count); // the one that worked keeps its entry, for when the client goes back
        Assert.NotNull(clients.Verify(works.Id, secret!));
    }

    [Fact]
    public void A_company_with_one_computer_waits_for_nothing()
    {
        Add(Windows, false, "PC-1");

        Assert.Equal(New, Told("PC-1"));
    }
}
