namespace RabbidLab.Server;

/// <summary>who's asking, and what they get to see of Links</summary>
internal sealed record LinkViewer(string Person, IReadOnlySet<string> Roles, bool Manages, bool IsPreview)
{
    public static LinkViewer Of(HttpContext context)
    {
        var who = Who.Of(context.User);
        var roles = context.RequestServices.GetRequiredService<Roles>().Of(who).Select(role => role.Id).ToHashSet();
        return new LinkViewer(UserKeys.PersonOf(who), roles, Access.Can(context, Permissions.LinksEdit), who.As is not null);
    }

    /// <summary>someone's own links stay private, also in a preview of them</summary>
    public bool Sees(Link link) => !(IsPreview && link.Owner is not null) && Links.Sees(link, Person, Roles, Manages);

    /// <summary>null when it's gone or not theirs to see, the page doesn't get to know which</summary>
    public Link? Find(Links links, string? id) => links.All().FirstOrDefault(link => link.Id == id && Sees(link));
}
