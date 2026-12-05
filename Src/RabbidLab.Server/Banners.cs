using System.Text.Json;

namespace RabbidLab.Server;

/// <summary>An alert shown across the console until someone acknowledges it.</summary>
public sealed class BannerItem
{
    public string Id { get; set; } = "";
    public DateTime At { get; set; }
    public string Title { get; set; } = "";
    public string Text { get; set; } = "";

    /// <summary>down, warn, note or test, as the alert had it.</summary>
    public string Tone { get; set; } = "";
    public DateTime? AckAt { get; set; }
    public string? AckBy { get; set; }
}

public sealed class BannersFile
{
    public List<BannerItem> Items { get; set; } = [];
}

/// <summary>One to acknowledge by id, or every one when Id is empty.</summary>
public sealed record BannerAckForm(string? Id);

/// <summary>
/// The Console banner: an alert sent to it stays across every page, for people who may see alert banners, until one of
/// them acknowledges it. Kept in banners.json so a restart doesn't lose one nobody has seen.
/// </summary>
public sealed class Banners(DataFolder folder, TimeProvider clock)
{
    private const int Most = 200; // kept, acknowledged ones included; the oldest go first
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private readonly JsonFile<BannersFile> file = folder.Json<BannersFile>("banners.json", Json);
    private TaskCompletionSource changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private long version = 1;

    /// <summary>Goes up each time one is raised or acknowledged; a page waits on it.</summary>
    public long Version
    {
        get { lock (file.Gate) { return version; } }
    }

    /// <summary>Raises one from an alert. An all-clear raises nothing: what it clears stays until acknowledged.</summary>
    public void Raise(MailNote note)
    {
        if (note.Tone == "up")
        {
            return;
        }
        var text = note.Card?.Line is { Length: > 0 } line ? line.Replace(" {when}", "").Replace("{when}", "").Trim()
            : string.Join(" · ", note.Facts.Take(3).Select(f => $"{f.Label}: {f.Value}"));
        lock (file.Gate)
        {
            var f = file.Read();
            f.Items.Add(new BannerItem
            {
                Id = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(6)).ToLowerInvariant(),
                At = clock.GetUtcNow().UtcDateTime, Title = note.Card?.Title ?? note.Subject, Text = text, Tone = note.Card?.Banner == "test" ? "test" : note.Tone,
            });
            if (f.Items.Count > Most)
            {
                f.Items.RemoveRange(0, f.Items.Count - Most);
            }
            file.Save(f);
            Bump();
        }
    }

    /// <summary>The ones nobody has acknowledged, newest first.</summary>
    public List<BannerItem> Open()
    {
        lock (file.Gate)
        {
            return [.. file.Read().Items.Where(i => i.AckAt is null).OrderByDescending(i => i.At)];
        }
    }

    /// <summary>Acknowledges one by id, or every open one when id is empty. What was acknowledged, by title.</summary>
    public List<string> Acknowledge(string? id, string who)
    {
        lock (file.Gate)
        {
            var f = file.Read();
            var hit = f.Items.Where(i => i.AckAt is null && (string.IsNullOrEmpty(id) || i.Id == id)).ToList();
            if (hit.Count == 0)
            {
                return [];
            }
            var now = clock.GetUtcNow().UtcDateTime;
            foreach (var i in hit)
            {
                i.AckAt = now;
                i.AckBy = who;
            }
            file.Save(f);
            Bump();
            return [.. hit.Select(i => i.Title)];
        }
    }

    /// <summary>Returns when something changes after this version, or after a while with nothing.</summary>
    public async Task Wait(long since, TimeSpan most, CancellationToken stop)
    {
        Task wait;
        lock (file.Gate)
        {
            if (version != since)
            {
                return;
            }
            wait = changed.Task;
        }
        try
        {
            await wait.WaitAsync(most, stop);
        }
        catch (TimeoutException)
        {
            // Nothing changed: the page asks again.
        }
    }

    // Under the lock: the next version, and whoever waits is told.
    private void Bump()
    {
        version++;
        var was = changed;
        changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        was.TrySetResult();
    }
}

public static class BannersApi
{
    private static object View(Banners banners) => new
    {
        version = banners.Version,
        items = banners.Open().Select(i => new { i.Id, i.At, i.Title, i.Text, i.Tone }).ToList(),
    };

    public static void MapBannersApi(this WebApplication app)
    {
        // The open ones. With since, it waits for a change (25 s at most), so an open console hears at once and asks rarely.
        app.MapGet("/api/banners", async (long? since, HttpContext context, Banners banners, CancellationToken stop) =>
        {
            if (!Access.Can(context, Permissions.AlertsBanner))
            {
                return Access.NotAllowed();
            }
            if (since is { } v)
            {
                await banners.Wait(v, TimeSpan.FromSeconds(25), stop);
            }
            return Results.Ok(View(banners));
        });

        app.MapPost("/api/banners/acknowledge", (BannerAckForm form, HttpContext context, Banners banners, ActivityLog log) =>
        {
            if (Access.RefuseUnless(context, Permissions.AlertsBanner) is { } refused)
            {
                return refused;
            }
            var done = banners.Acknowledge(form.Id, ActivityLog.Who(context));
            if (done.Count > 0)
            {
                log.Record(context, "sensors", "banner.ack", done.Count == 1 ? $"Acknowledged the alert banner: {done[0]}" : $"Acknowledged {done.Count} alert banners");
            }
            return Results.Ok(View(banners));
        });
    }
}
