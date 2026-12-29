namespace RabbidLab.Server;

/// <summary>by person, then link id</summary>
public sealed class LinkOpensFile
{
    public Dictionary<string, Dictionary<string, List<DateTime>>> People { get; set; } = [];
}

/// <summary>when each person opened a link. Not in links.json, or every click makes all open pages read the links again</summary>
public sealed class LinkOpens(DataFolder folder, TimeProvider clock)
{
    private const int MostPerLink = 100;
    private static readonly TimeSpan Week = TimeSpan.FromDays(7);

    private readonly JsonFile<LinkOpensFile> file = folder.Json<LinkOpensFile>("link-opens.json", JsonStyle.Compact);

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public object Opened(string person, string id)
    {
        lock (file.Gate)
        {
            var saved = file.Read();
            var links = new Dictionary<string, List<DateTime>>(saved.People.GetValueOrDefault(person) ?? []);
            var thisWeek = (links.GetValueOrDefault(id) ?? []).Where(time => Now - time < Week);
            links[id] = [.. thisWeek.Append(Now).TakeLast(MostPerLink)];

            saved.People = new(saved.People) { [person] = links };
            file.Save(saved);
            return View(links[id]);
        }
    }

    /// <summary>by link id</summary>
    public Dictionary<string, object> Of(string person)
    {
        lock (file.Gate)
        {
            var links = file.Read().People.GetValueOrDefault(person) ?? [];
            return links.Where(link => link.Value.Count > 0).ToDictionary(link => link.Key, link => View(link.Value));
        }
    }

    private object View(List<DateTime> times) => new { last = times[^1], week = times.Count(time => Now - time < Week) };

    public void Forget(string id)
    {
        lock (file.Gate)
        {
            var saved = file.Read();
            if (!saved.People.Values.Any(links => links.ContainsKey(id)))
            {
                return;
            }

            saved.People = saved.People.ToDictionary(person => person.Key, person => Without(person.Value, id));
            file.Save(saved);
        }
    }

    private static Dictionary<string, List<DateTime>> Without(Dictionary<string, List<DateTime>> links, string id) =>
        links.Where(link => link.Key != id).ToDictionary();
}
