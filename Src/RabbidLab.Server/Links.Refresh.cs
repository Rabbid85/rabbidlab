using System.Net;

namespace RabbidLab.Server;

public sealed partial class Links
{
    /// <summary>fills in what's missing from the site. What someone typed or uploaded stays. Null when the link is gone</summary>
    public async Task<LinkRefreshed?> Refresh(string id, CancellationToken stop, bool guarded = true)
    {
        var before = All().FirstOrDefault(link => link.Id == id);
        if (before is null)
        {
            return null;
        }
        if (before.Test is not null)
        {
            return new LinkRefreshed(before, [], null);
        }

        // could be an upload or the site's own, the site knows
        var isUnknown = before.Icon != Link.NoIcon && before.IconFrom is null or Link.Unknown;
        var unknownIcon = isUnknown ? before.Icon : null;
        var describe = Describes();
        var look = await SiteReader.Look(before.Url, new LookOptions(guarded, describe, unknownIcon), stop);

        lock (file.Gate)
        {
            var saved = file.Read();
            var index = IndexOf(saved, id);
            if (index < 0)
            {
                return null;
            }

            var now = saved.Links[index];
            if (now.Url != before.Url)
            {
                return new LinkRefreshed(now, [], null);
            }

            var link = now.Copy();
            RefreshIcon(link, look, unknownIcon);
            RefreshDescription(link, look, describe);
            if (link.Address is null && IPAddress.TryParse(look.Address, out var ip) && SiteAddress.IsOnLan(ip))
            {
                link.Address = look.Address;
            }

            var changed = Changed(now, link);
            if (changed.Count > 0 || link.IconFrom != now.IconFrom)
            {
                saved.Links[index] = link;
                Store(saved);
            }
            return new LinkRefreshed(link, changed, changed.Count == 0 ? look.Problem : null);
        }
    }

    private static List<string> Changed(Link before, Link after)
    {
        var changed = new List<string>();
        if (after.Icon != before.Icon)
        {
            changed.Add("icon");
        }
        if (after.Description != before.Description)
        {
            changed.Add("description");
        }
        if (after.Address != before.Address)
        {
            changed.Add("IP");
        }
        return changed;
    }

    private static void RefreshIcon(Link link, LinkLook look, string? unknownIcon)
    {
        var isUnknown = link.Icon is not null && link.Icon == unknownIcon;
        if (isUnknown && look.Problem is not null)
        {
            link.IconFrom = Link.Unknown;
            return;
        }
        if (isUnknown && !look.Served)
        {
            link.IconFrom = Link.Uploaded;
            return;
        }

        var isFromSite = link.IconFrom is not (null or Link.Uploaded or Link.Unknown);
        var canChange = link.Icon is null || isUnknown || isFromSite && link.Icon != Link.NoIcon && look.Problem is null;
        if (canChange && look.Icon is not null && (isUnknown || look.Icon != link.Icon))
        {
            link.Icon = look.Icon;
            link.IconFrom = look.IconFrom;
        }
    }

    private static void RefreshDescription(Link link, LinkLook look, bool describe)
    {
        if (link.Description is not null && !KnownSites.IsOurs(link.Description))
        {
            return;
        }

        var known = describe ? KnownSites.Describe(link.Name, link.Url) : null;
        var description = known ?? PlainText.Line(look.Description, MostDescription);

        // no answer is no reason to drop the one it has
        if (description is not null || look.Problem is null)
        {
            link.Description = description;
        }
    }
}
