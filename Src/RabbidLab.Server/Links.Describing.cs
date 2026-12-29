namespace RabbidLab.Server;

public sealed partial class Links
{
    private Task describing = Task.CompletedTask;

    public bool Describes()
    {
        lock (file.Gate)
        {
            return file.Read().Describe;
        }
    }

    /// <summary>off takes the ones we wrote away again, typed ones stay</summary>
    public void SetDescribe(bool on)
    {
        lock (file.Gate)
        {
            var saved = file.Read();
            if (saved.Describe == on)
            {
                return;
            }

            saved.Describe = on;
            saved.Described = false;
            for (var i = 0; i < saved.Links.Count && !on; i++)
            {
                if (KnownSites.IsOurs(saved.Links[i].Description))
                {
                    Change(saved, i, link => link.Description = null);
                }
            }
            Store(saved);
        }
    }

    /// <summary>once after it's turned on, for the links that were here already</summary>
    public Task Describing()
    {
        lock (file.Gate)
        {
            var saved = file.Read();
            if (saved.Describe && !saved.Described && describing.IsCompleted)
            {
                describing = Task.Run(DescribeAll);
            }
            return describing;
        }
    }

    private async Task DescribeAll()
    {
        List<Link> links;
        lock (file.Gate)
        {
            links = [.. file.Read().Links.Where(link => link.Description is null || IsWeb(link.Url))];
        }

        using var room = new SemaphoreSlim(ChecksAtOnce);
        var descriptions = await Task.WhenAll(links.Select(link => DescriptionFor(link, room)));

        lock (file.Gate)
        {
            var saved = file.Read();

            // turned off while we were reading
            if (!saved.Describe)
            {
                return;
            }

            var hasChanges = false;
            foreach (var (link, description) in links.Zip(descriptions))
            {
                var index = IndexOf(saved, link.Id);
                if (description is null || index < 0 || IsEdited(link, saved.Links[index]))
                {
                    continue;
                }
                Change(saved, index, changed => changed.Description = description);
                hasChanges = true;
            }

            saved.Described = true;
            file.Save(saved);
            if (hasChanges)
            {
                revision++;
            }
        }
    }

    private static bool IsEdited(Link before, Link now) => now.Description != before.Description || now.Url != before.Url;

    // null leaves it the way it is
    private static async Task<string?> DescriptionFor(Link link, SemaphoreSlim room)
    {
        var known = KnownSites.Describe(link.Name, link.Url);
        if (!IsWeb(link.Url) || known is not null && link.Description is null)
        {
            return known;
        }

        await room.WaitAsync();
        try
        {
            using var timeout = new CancellationTokenSource(SiteReader.Timeout);
            var site = new Uri(link.Url);
            var page = await SiteHttp.ReadPage(SiteHttp.Any, site, timeout.Token);
            if (link.Description is not null && !IsFromSite(link.Description, page.Description))
            {
                return null;
            }

            // pages on the internet mention all kinds of products
            var isOnLan = await SiteAddress.IpOf(site.Host, timeout.Token) is { } ip && SiteAddress.IsOnLan(ip);
            return known ?? KnownSites.Describe(link.Name, link.Url, isOnLan ? page.Html : null);
        }
        catch (Exception e) when (SiteHttp.IsNoAnswer(e))
        {
            return link.Description is null ? known : null;
        }
        finally
        {
            room.Release();
        }
    }

    // could be cut off, a description only goes up to 200
    private static bool IsFromSite(string description, string? fromSite) =>
        description == fromSite
        || description.Length >= 100 && fromSite?.StartsWith(description, StringComparison.Ordinal) == true;
}
