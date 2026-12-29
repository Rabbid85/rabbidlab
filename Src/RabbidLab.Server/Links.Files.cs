namespace RabbidLab.Server;

public sealed partial class Links
{
    /// <summary>without the links only one person sees</summary>
    public LinksExport Export()
    {
        lock (file.Gate)
        {
            var saved = file.Read();
            var times = CheckTimes.Of(saved);
            return new LinksExport(
                LinksExport.Is,
                1,
                Now,
                new LinkChecksForm(times.Every, times.DownAfter),
                Known(saved),
                [.. saved.Links.Where(link => link.Owner is null).Select(ToForm)]);
        }
    }

    private static LinkForm ToForm(Link link) => new(
        link.Name,
        link.Url,
        link.Description,
        link.Address,
        link.Group,
        link.Icon,
        link.Place,
        Who: link.Roles is { Count: > 0 } ? "roles" : null,
        Roles: link.Roles,
        Catalog: link.Catalog);

    /// <summary>adds what isn't here yet, null when it's some other file</summary>
    public LinksImported? Import(LinksExport export, string by)
    {
        if (export.Kind != LinksExport.Is || export.Links is null && export.Groups is null)
        {
            return null;
        }

        lock (file.Gate)
        {
            var saved = file.Read();
            var before = Known(saved);
            var groups = Known(saved);
            foreach (var name in export.Groups ?? [])
            {
                // one that's here already just stays
                Grouping.Add(groups, name);
            }
            saved.Groups = groups;

            var saver = new LinkSaver(by);
            var known = saved.Links.Select(link => link.Url).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var skipped = 0;
            var refused = 0;
            foreach (var form in export.Links ?? [])
            {
                if (Clean(form.Url) is { } url && !known.Add(url))
                {
                    skipped++;
                }
                else if (Put(saved, null, form, saver).Problem is not null)
                {
                    refused++;
                }
            }
            Store(saved);

            var added = (export.Links?.Count ?? 0) - skipped - refused;
            var hasChecks = export.Checks is { } checks && SetChecks(checks.Every, checks.DownAfter) is null;
            return new LinksImported(added, saved.Groups.Count - before.Count, skipped, refused, hasChecks);
        }
    }
}
