namespace RabbidLab.Server;

/// <summary>one person's view, and the links they made bigger on the board: w is wide, b is big</summary>
public sealed class LinkLayout
{
    public string? View { get; set; }
    public Dictionary<string, string> Sizes { get; set; } = [];
}

public sealed class LinkLayoutsFile
{
    public Dictionary<string, LinkLayout> People { get; set; } = [];
}

/// <summary>a new view, or a new size for one link</summary>
public sealed record LinkLayoutForm(string? View, string? Id, string? Size);

/// <summary>how each person looks at Links. Not in links.json, or every change makes all open pages read the links again</summary>
public sealed class LinkLayouts(DataFolder folder)
{
    private const string Start = "panels";
    private const string Small = "s";

    private static readonly IReadOnlySet<string> Views =
        new HashSet<string> { Start, "plain", "logos", "pictures", "board", "folders", "list" };

    private static readonly IReadOnlySet<string> Sizes = new HashSet<string> { Small, "w", "b" };

    private readonly JsonFile<LinkLayoutsFile> file = folder.Json<LinkLayoutsFile>("link-layouts.json", JsonStyle.Compact);

    public object Of(string person)
    {
        lock (file.Gate)
        {
            return Shown(file.Read().People.GetValueOrDefault(person));
        }
    }

    public object Set(string person, LinkLayoutForm form, IReadOnlySet<string> visibleLinks)
    {
        if (form.View is not null && !Views.Contains(form.View))
        {
            throw new ToolProblem("That is not a view Links has.");
        }
        if (form.Id is not null && !(visibleLinks.Contains(form.Id) && Sizes.Contains(form.Size ?? "")))
        {
            throw new ToolProblem("Link not found, or not a size a link can be.");
        }

        lock (file.Gate)
        {
            var saved = file.Read();
            var old = saved.People.GetValueOrDefault(person);
            var layout = new LinkLayout
            {
                View = form.View ?? old?.View,

                // drops the ones that were deleted
                Sizes = (old?.Sizes ?? []).Where(size => visibleLinks.Contains(size.Key)).ToDictionary(),
            };

            if (form.Id is not null && form.Size == Small)
            {
                layout.Sizes.Remove(form.Id);
            }
            else if (form.Id is not null)
            {
                layout.Sizes[form.Id] = form.Size!;
            }

            saved.People = new(saved.People) { [person] = layout };
            file.Save(saved);
            return Shown(layout);
        }
    }

    public void Forget(string id)
    {
        lock (file.Gate)
        {
            var saved = file.Read();
            if (!saved.People.Values.Any(layout => layout.Sizes.ContainsKey(id)))
            {
                return;
            }

            saved.People = saved.People.ToDictionary(person => person.Key, person => Without(person.Value, id));
            file.Save(saved);
        }
    }

    private static LinkLayout Without(LinkLayout layout, string id) => new()
    {
        View = layout.View,
        Sizes = layout.Sizes.Where(size => size.Key != id).ToDictionary(),
    };

    private static object Shown(LinkLayout? layout) => new
    {
        view = Views.Contains(layout?.View ?? "") ? layout!.View : Start,
        sizes = layout?.Sizes ?? [],
    };
}
