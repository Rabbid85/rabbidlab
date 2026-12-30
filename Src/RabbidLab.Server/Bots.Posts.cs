namespace RabbidLab.Server;

// posts written here, which can be edited and deleted later
public sealed partial class Bots
{
    private const int KeepPosts = 100;
    private const int LongestTitle = 256;
    private const int LongestText = 4000;

    /// <summary>post it, or change the post it names, and give back its id</summary>
    public async Task<string> Write(string id, BotPostForm form, string by)
    {
        var message = new BotMessage((form.Title ?? "").Trim(), (form.Text ?? "").Trim());
        if (message.Text.Length == 0)
        {
            throw new BotProblem("Write the text first.");
        }
        if (message.Title.Length > LongestTitle)
        {
            throw new BotProblem("The title can be up to 256 characters.");
        }
        if (message.Text.Length > LongestText)
        {
            throw new BotProblem("The text can be up to 4,000 characters.");
        }

        if (string.IsNullOrEmpty(form.Post))
        {
            return await AddPost(id, form.Channel ?? "", message, by);
        }

        await ChangePost(id, form.Post, message, by);
        return form.Post;
    }

    private async Task<string> AddPost(string id, string channel, BotMessage message, string by)
    {
        var post = new BotPost
        {
            Id = await Line(id).Post(channel, message),
            Channel = channel,
            Title = message.Title,
            Text = message.Text,
            By = by,
            At = Now,
        };
        Change(id, bot => bot.Posts = [post, .. bot.Posts.Take(KeepPosts - 1)]);
        Wrote(id, by, $"Posted “{Short(message.Title, message.Text)}”");
        return post.Id;
    }

    private async Task ChangePost(string id, string post, BotMessage message, string by)
    {
        var line = Line(id);
        var old = PostOf(id, post) ?? throw new BotProblem("This post is no longer in the list.");
        await line.Edit(old.Channel, post, message);

        Change(id, bot =>
        {
            if (bot.Posts.Find(saved => saved.Id == post) is not { } saved)
            {
                return;
            }

            saved.Title = message.Title;
            saved.Text = message.Text;
            saved.At = Now;
        });
        Wrote(id, by, $"Changed the post “{Short(message.Title, message.Text)}”");
    }

    public async Task DeletePost(string id, string post, string by)
    {
        if (PostOf(id, post) is not { } old)
        {
            return;
        }

        await Line(id).Delete(old.Channel, post);
        Change(id, bot => bot.Posts.RemoveAll(saved => saved.Id == post));
        Wrote(id, by, $"Deleted the post “{Short(old.Title, old.Text)}”");
    }

    private BotPost? PostOf(string id, string post) => Get(id).Posts.Find(saved => saved.Id == post);

    // enough of it for the activity log
    private static string Short(string title, string text)
    {
        var line = title.Length > 0 ? title : text.ReplaceLineEndings(" ");
        return line.Length > 60 ? line[..60] + "…" : line;
    }
}
