using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Updater;

namespace RabbidLab.Tests;

/// <summary>how open pages hear about an update: the one that didn't click is told as soon as the one that did</summary>
public sealed class UpdatePageTests : AppTests
{
    [Fact]
    public async Task A_page_that_shows_the_current_step_is_held_until_the_step_changes()
    {
        var admin = await App.SignedIn();
        var now = (await admin.GetJson("/api/update")).Text("status");

        // asked without saying what it shows, or with another step, it answers at once
        await admin.GetAsync("/api/update").WaitAsync(TimeSpan.FromSeconds(5));
        await admin.GetAsync("/api/update?after=downloading").WaitAsync(TimeSpan.FromSeconds(5));

        // with the current step it waits until something changes
        var other = await App.SignedIn();
        var waiting = admin.GetAsync($"/api/update?after={now}");

        // a fixed wait, because nothing may happen in it
        await Task.Delay(500);
        Assert.False(waiting.IsCompleted);

        Assert.True((await other.PostAsync("/api/update/install", null).Json()).Is("chosen"));
        await waiting.WaitAsync(TimeSpan.FromSeconds(10)).Ok();
    }

    [Fact]
    public async Task Opening_a_page_asks_GitHub_unless_it_was_asked_a_moment_ago()
    {
        var admin = await App.SignedIn();
        var engine = App.Services.GetRequiredService<UpdateEngine>();
        await Wait.Until(() => App.Updates.Checks == 1, "the check every start makes");
        App.Updates.CheckedAt = DateTime.UtcNow.AddMinutes(-2);

        await admin.GetAsync("/api/update?opened=true").Ok();
        await Wait.Until(() => App.Updates.Checks == 2 && !engine.Checking, "the check for the page");

        // whether to ask again is decided before the page is answered
        await admin.GetAsync("/api/update?opened=true").Ok();
        await admin.GetAsync("/api/update").Ok();
        await Wait.Until(() => !engine.Checking, "a check that should not be there");
        Assert.Equal(2, App.Updates.Checks);
    }
}
