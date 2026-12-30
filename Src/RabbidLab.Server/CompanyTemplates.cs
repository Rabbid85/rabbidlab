namespace RabbidLab.Server;

/// <summary>the company templates of this server</summary>
public sealed class CompanyTemplates(DataFolder folder, TimeProvider clock)
{
    public const int LongestName = 80;
    private const int LongestAbout = 200;
    private const int Most = 50;
    private static readonly string TooMany = $"You can have up to {Most} templates.";

    /// <summary>the answer for a template somebody deleted in the meantime</summary>
    public const string Gone = "That template no longer exists.";

    private readonly JsonFile<CompanyTemplatesFile> file = folder.Json<CompanyTemplatesFile>("templates.json", JsonStyle.Indented);

    public IReadOnlyList<CompanyTemplate> All()
    {
        lock (file.Gate)
        {
            return [.. file.Read().Templates.OrderBy(template => template.Name, StringComparer.OrdinalIgnoreCase)];
        }
    }

    public CompanyTemplate? Find(string? id) => All().FirstOrDefault(template => template.Id == id);

    /// <summary>adds one, or changes the one with this id. known is what exists right now, other picks are left out</summary>
    public (CompanyTemplate? Template, string? Problem) Save(CompanyTemplateForm form, IReadOnlySet<string> known, string by)
    {
        var name = form.Name?.Trim() ?? "";
        var about = PlainText.Line(form.About, int.MaxValue);
        List<string> picks = [.. (form.Picks ?? []).Where(known.Contains).Distinct()];
        if (Problem(name, about, picks) is { } problem)
        {
            return (null, problem);
        }

        lock (file.Gate)
        {
            var saved = file.Read();
            if (saved.Templates.Exists(other => other.Id != form.Id && IsNamed(other, name)))
            {
                return (null, $"A template named {name} already exists.");
            }

            var template = saved.Templates.Find(other => other.Id == form.Id);
            if (template is null)
            {
                if (!string.IsNullOrEmpty(form.Id))
                {
                    return (null, Gone);
                }

                if (saved.Templates.Count >= Most)
                {
                    return (null, TooMany);
                }

                template = new CompanyTemplate { Id = Ids.New() };
                saved.Templates.Add(template);
            }

            template.Name = name;
            template.About = about;
            template.Picks = picks;
            template.By = by;
            template.Changed = clock.GetUtcNow().UtcDateTime;
            file.Save(saved);
            return (template, null);
        }
    }

    public (CompanyTemplate? Template, string? Problem) Copy(string id, string by)
    {
        lock (file.Gate)
        {
            var saved = file.Read();
            if (saved.Templates.Find(template => template.Id == id) is not { } original)
            {
                return (null, Gone);
            }

            if (saved.Templates.Count >= Most)
            {
                return (null, TooMany);
            }

            var copy = new CompanyTemplate
            {
                Id = Ids.New(),
                Name = CopyName(original.Name, saved.Templates),
                About = original.About,
                Picks = [.. original.Picks],
                By = by,
                Changed = clock.GetUtcNow().UtcDateTime,
            };
            saved.Templates.Add(copy);
            file.Save(saved);
            return (copy, null);
        }
    }

    /// <summary>gives back what was deleted, null when it was gone already</summary>
    public CompanyTemplate? Delete(string id)
    {
        lock (file.Gate)
        {
            var saved = file.Read();
            var template = saved.Templates.Find(other => other.Id == id);
            if (template is not null)
            {
                saved.Templates.Remove(template);
                file.Save(saved);
            }

            return template;
        }
    }

    private static string? Problem(string name, string? about, List<string> picks)
    {
        if (name.Length == 0)
        {
            return "Name is required.";
        }

        if (name.Length > LongestName || name.Any(char.IsControl))
        {
            return $"Names can be up to {LongestName} characters.";
        }

        if (about?.Length > LongestAbout)
        {
            return $"The description can be up to {LongestAbout} characters.";
        }

        return picks.Count == 0 ? "Select at least one item for the template." : null;
    }

    private static bool IsNamed(CompanyTemplate template, string name) =>
        string.Equals(template.Name, name, StringComparison.OrdinalIgnoreCase);

    // "Small office copy", then "Small office copy 2", with room left for the number
    private static string CopyName(string name, List<CompanyTemplate> others)
    {
        const int Room = 9;
        var start = name.Length > LongestName - Room ? name[..(LongestName - Room)].Trim() : name;
        var copy = $"{start} copy";
        for (var number = 2; others.Exists(other => IsNamed(other, copy)); number++)
        {
            copy = $"{start} copy {number}";
        }

        return copy;
    }
}
