namespace RabbidLab.Tests;

/// <summary>How open pages hear about an update: the one that didn't click is told as soon as the one that did.</summary>
public sealed class UpdatePageTests : AppTests
{
    [Fact]
    public async Task A_page_that_shows_the_current_step_is_held_until_the_step_changes()
    {
        var admin = await App.SignedIn();
        var now = (await admin.GetJson("/api/update")).Text("status");

        // Asked without saying what it shows, or showing something else: answered at once.
        await admin.GetAsync("/api/update").WaitAsync(TimeSpan.FromSeconds(5));
        await admin.GetAsync("/api/update?after=downloading").WaitAsync(TimeSpan.FromSeconds(5));

        // A page showing the current step waits on the long-poll and is answered the moment Install now is clicked on another page.
        var other = await App.SignedIn();
        var waiting = admin.GetAsync($"/api/update?after={now}");
        await Task.Delay(500);
        Assert.False(waiting.IsCompleted);

        var clicked = await other.PostAsync("/api/update/install", null);
        clicked.EnsureSuccessStatusCode();
        Assert.True((await clicked.Json()).Is("chosen"));

        var heard = await waiting.WaitAsync(TimeSpan.FromSeconds(10));
        heard.EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task Opening_a_page_asks_GitHub_unless_it_was_asked_a_moment_ago()
    {
        var admin = await App.SignedIn();
        await Task.Delay(300); // anything asked when the server started has been asked by now
        App.Updates.CheckedAt = DateTime.UtcNow.AddMinutes(-2);
        var before = App.Updates.Checks;
        await admin.GetAsync("/api/update?opened=true").Ok();
        for (var i = 0; i < 100 && App.Updates.Checks == before; i++)
        {
            await Task.Delay(50);
        }

        Assert.Equal(before + 1, App.Updates.Checks);

        // Asked again straight away, or by the page staying open: GitHub isn't asked again so soon.
        await admin.GetAsync("/api/update?opened=true").Ok();
        await admin.GetAsync("/api/update").Ok();
        await Task.Delay(300);
        Assert.Equal(before + 1, App.Updates.Checks);
    }
}
