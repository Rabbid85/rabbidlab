namespace RabbidLab.Server;

public sealed class BannerItem
{
    public string Id { get; set; } = "";
    public DateTime At { get; set; }
    public string Title { get; set; } = "";
    public string Text { get; set; } = "";

    /// <summary>down, warn, note or test</summary>
    public string Tone { get; set; } = "";

    /// <summary>the watched program it's about</summary>
    public string? Sighting { get; set; }
    public DateTime? AckAt { get; set; }
    public string? AckBy { get; set; }
}

public sealed class BannersFile
{
    public List<BannerItem> Items { get; set; } = [];
}

/// <summary>no id means all of them</summary>
public sealed record BannerAckForm(string? Id);

/// <summary>alerts on top of every page until somebody acknowledges them</summary>
public sealed class Banners(DataFolder folder, TimeProvider clock)
{
    private const int Most = 200;

    private readonly JsonFile<BannersFile> file = folder.Json<BannersFile>("banners.json", JsonStyle.Indented);
    private TaskCompletionSource changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private long version = 1;

    /// <summary>goes up with every change, the pages wait on it</summary>
    public long Version
    {
        get
        {
            lock (file.Gate)
            {
                return version;
            }
        }
    }

    public void Raise(MailNote note)
    {
        // "back up" doesn't clear anything, someone still has to see the outage
        if (note.Tone == "up")
        {
            return;
        }

        var text = note.Card is { Line.Length: > 0 } card
            ? card.LineWithTime().Trim()
            : string.Join(" · ", note.Facts.Take(3).Select(fact => $"{fact.Label}: {fact.Value}"));
        lock (file.Gate)
        {
            var saved = file.Read();
            saved.Items.Add(new BannerItem
            {
                Id = Ids.New(),
                At = clock.GetUtcNow().UtcDateTime,
                Title = note.Card?.Title ?? note.Subject,
                Text = text,
                Tone = note.Card?.Banner == "test" ? "test" : note.Tone,
                Sighting = note.Sighting,
            });
            if (saved.Items.Count > Most)
            {
                saved.Items.RemoveRange(0, saved.Items.Count - Most);
            }
            file.Save(saved);
            WakePages();
        }
    }

    /// <summary>not acknowledged yet, newest first</summary>
    public List<BannerItem> Open()
    {
        lock (file.Gate)
        {
            return [.. file.Read().Items.Where(item => item.AckAt is null).OrderByDescending(item => item.At)];
        }
    }

    /// <summary>the answer is their titles</summary>
    public List<string> Acknowledge(string? id, string by)
    {
        lock (file.Gate)
        {
            var saved = file.Read();
            var items = saved.Items.Where(item => item.AckAt is null && (string.IsNullOrEmpty(id) || item.Id == id)).ToList();
            if (items.Count == 0)
            {
                return [];
            }

            var now = clock.GetUtcNow().UtcDateTime;
            foreach (var item in items)
            {
                item.AckAt = now;
                item.AckBy = by;
            }
            file.Save(saved);
            WakePages();
            return [.. items.Select(item => item.Title)];
        }
    }

    /// <summary>something on the bar changed, every open page reads it again</summary>
    public void Redraw()
    {
        lock (file.Gate)
        {
            WakePages();
        }
    }

    /// <summary>until something changes after this version, or it's been long enough</summary>
    public async Task Wait(long since, TimeSpan longest, CancellationToken stop)
    {
        Task change;
        lock (file.Gate)
        {
            if (version != since)
            {
                return;
            }
            change = changed.Task;
        }

        try
        {
            await change.WaitAsync(longest, stop);
        }
        catch (Exception e) when (e is TimeoutException or OperationCanceledException)
        {
            // the page asks again
        }
    }

    // under the lock
    private void WakePages()
    {
        version++;
        changed.TrySetResult();
        changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
