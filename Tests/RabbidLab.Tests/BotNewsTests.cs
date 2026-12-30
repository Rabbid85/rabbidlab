using RabbidLab.Server;

namespace RabbidLab.Tests;

/// <summary>what a bot posts about Rabbid Lab and about itself, and where</summary>
public sealed class BotNewsTests : BotsTestBase
{
    private static readonly BotNews Nightly =
        new(Bots.JobDone, new BotMessage("Job completed: Nightly", "It ran on 2 computers.", "ok"));

    [Fact]
    public async Task News_goes_to_the_channel_picked_for_it()
    {
        var id = await AddBot();
        await Store.Tell(Nightly);
        Assert.Empty(Line.Posts);

        await Refused("cannot post there", $"/{id}/tell", Told(Bots.JobDone, "12"));
        await Done($"/{id}/tell", Told(Bots.JobDone, "11"));
        await Store.Tell(Nightly);
        await Store.Tell(Nightly with { Event = Bots.JobFailed });
        Assert.Equal(("11", Nightly.Message), Assert.Single(Line.Posts));

        await TurnOff(id, Bots.Notify);
        await Store.Tell(Nightly);
        Assert.Single(Line.Posts);
    }

    [Fact]
    public async Task What_the_bot_does_is_posted_in_the_channel_picked_for_it()
    {
        var id = await AddBot();
        Store.Wrote(id, "Avery", "Rules changed");

        // news goes out in order, so once this one is posted the change above had no channel to go to
        await Done($"/{id}/tell", Told(Bots.Broken, "10"));
        Store.Failed(id, "Could not ban Taylor", "No access.");
        await Until(() => !Line.Posts.IsEmpty);
        Assert.Equal("Could not ban Taylor", Line.Posts.Single().Message.Title);

        await Done($"/{id}/tell", Told(Bots.Own, "11"));
        Assert.Equal(6, Store.Get(id).Tell.Count);

        await Until(() => Line.Posts.Count == 2);
        var (channel, message) = Line.Posts.Last();
        Assert.Equal("11", channel);
        Assert.Equal("Everything the bot does: posted in #alerts", message.Title);

        await Done($"/{id}/tell", Told(Bots.Edited, "10"));
        var banned = DiscordLine.OfModeration("Taylor", "was banned", "Sam", "Spam links", "bad");
        Store.Wrote(id, "Sam", "Banned Taylor: Spam links", banned);
        await Until(() => Line.Posts.Count == 4);
        Assert.Equal(["10", "11", "10", "11"], Line.Posts.Select(post => post.Channel));
        Assert.Equal(new BotMessage("Taylor was banned", "By Sam. Reason: Spam links", "bad"), Line.Posts.Last().Message);
        Assert.Equal("Banned Taylor: Spam links", Store.Get(id).Log[0].Text);
    }

    [Fact]
    public async Task The_channel_for_what_the_bot_does_can_be_a_new_one_or_none()
    {
        var id = await AddBot();
        var tell = $"/{id}/tell";
        await Refused("Select what to post", tell, Told(Bots.JobDone, Bots.NewChannel));
        await Refused("Select what to post", tell, Told("nothing", "10"));
        await Refused("cannot post there", tell, Told(Bots.Own, "12"));

        await Done(tell, Told(Bots.Broken, Bots.NewChannel));
        Assert.Equal("13", Store.Get(id).Tell[Bots.Broken]);

        await Done(tell, Told(Bots.Own, ""));
        Assert.Empty(Store.Get(id).Tell);
    }

    [Fact]
    public async Task What_the_bot_did_while_it_was_connecting_is_posted_once_it_is_online()
    {
        var id = await AddBot(new Dictionary<string, string> { [Bots.Edited] = "10" });
        Line.Online = false;
        var looks = Line.Looks;
        Store.Wrote(id, "Avery", "Bot restarted");
        await Until(() => Line.Looks > looks || !Line.Posts.IsEmpty);
        Assert.Empty(Line.Posts);

        Line.Online = true;
        await Until(() => Line.Posts.Count == 1);
        Assert.Equal("Bot restarted", Line.Posts.First().Message.Title);
    }

    [Fact]
    public async Task A_channel_that_cannot_be_posted_in_is_said_once_and_never_goes_round()
    {
        var id = await AddBot(new Dictionary<string, string>
        {
            [Bots.JobDone] = "10",
            [Bots.Broken] = "11",
            [Bots.Edited] = "11",
        });
        Line.CannotPost = "That channel no longer exists.";
        Store.Wrote(id, "Avery", "Rules changed");
        await Until(() => Store.Get(id).Log.Count == 3);
        await Store.Tell(Nightly);
        await Until(() => Store.Get(id).Log.Count == 5);
        Assert.Equal("Could not post “Rules changed”. That channel no longer exists.", Store.Get(id).Log[2].Text);

        // news goes out in order, so one that went round would be written down before the second of these
        foreach (var lines in new[] { 7, 9 })
        {
            Store.Wrote(id, "Avery", "Rules changed");
            await Until(() => Store.Get(id).Log.Count >= lines);
        }

        Assert.Equal(9, Store.Get(id).Log.Count);
    }

    [Fact]
    public async Task What_happens_in_Rabbid_Lab_reaches_the_bot()
    {
        await AddBot(new Dictionary<string, string> { [Bots.PcWaiting] = "10" });
        await Admin.PostAsJsonAsync("/api/clients/settings", new { approve = true }).Ok();
        await App.Join("PC-01");

        await Until(() => !Line.Posts.IsEmpty);
        var (channel, message) = Assert.Single(Line.Posts);
        Assert.Equal("10", channel);
        Assert.Contains("PC-01", message.Text);
    }

    [Fact]
    public void A_name_someone_chose_never_becomes_a_link_in_the_channel()
    {
        var said = DiscordLine.OfModeration("[Free](https://bad.example)", "was banned", "Sam", null, "bad").Message;
        Assert.DoesNotContain("https://", said.Title);
        Assert.Equal("By Sam.", said.Text);
    }

    [Fact]
    public void A_job_says_how_it_ended()
    {
        var now = DateTime.UtcNow;
        var completed = new JobRun { State = JobRunner.Done, Of = 3, By = "admin", Started = now, Finished = now.AddMinutes(4) };
        var good = BotsWorker.OfJob(completed, "Nightly");
        Assert.Equal(Bots.JobDone, good.Event);
        Assert.Equal("ok", good.Message.Tone);
        Assert.Contains("4 min", good.Message.Text);

        var failed = new JobRun { State = JobRunner.Failed, Problem = "No access.", By = "admin", Started = now };
        var bad = BotsWorker.OfJob(failed, "Nightly");
        Assert.Equal(Bots.JobFailed, bad.Event);
        Assert.Equal("bad", bad.Message.Tone);
        Assert.Contains("No access.", bad.Message.Text);
    }

    private static object Told(string what, string channel) => new { @event = what, channel };
}
