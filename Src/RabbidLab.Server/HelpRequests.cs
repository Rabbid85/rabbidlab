namespace RabbidLab.Server;

/// <summary>Settings > Help requests, kept in help-requests.json</summary>
public sealed class HelpSettings
{
    /// <summary>from before device policies, only read once to make them</summary>
    public bool On { get; set; } = true;

    /// <summary>how to reach IT, shown in the client above Ask IT for help</summary>
    public string Text { get; set; } = "";

    /// <summary>ids of the notifications a request goes to</summary>
    public List<string> To { get; set; } = [];

    /// <summary>put it in Alert history too</summary>
    public bool Alert { get; set; } = true;

    /// <summary>can hold {title}, {computer} and {user}</summary>
    public string Subject { get; set; } = HelpRequests.DefaultSubject;

    /// <summary>from before device policies, same as On</summary>
    public string Pictures { get; set; } = "all";

    /// <summary>send the computer's details along</summary>
    public bool Details { get; set; } = true;
}

public sealed record HelpSettingsForm(string? Text, List<string>? To, bool? Alert, string? Subject, bool? Details);

/// <summary>one screen, Data is a PNG or JPEG in base64</summary>
public sealed record HelpPicture(string? Name, string? Data);

public sealed record HelpFact(string? Label, string? Value);

/// <summary>what the client sends</summary>
public sealed record HelpForm(string? Title, string? Detail, string? User, List<HelpPicture>? Pictures, List<HelpFact>? Facts);

/// <summary>Ask IT for help: the settings, and passing requests on</summary>
public sealed class HelpRequests(DataFolder folder, Alerts alerts, Channels channels, TimeProvider clock)
{
    public const string DefaultSubject = "Help request: {title} on {computer}";
    public const int MostPictures = 6;
    public const int PictureBytes = 6 * 1024 * 1024;
    public static readonly string[] PictureModes = ["all", "ask", "never"];

    private const int TitleLength = 80;
    private const int DetailLength = 2000;
    private const int TextLength = 400;
    private const int SubjectLength = 160;
    private const int FilledSubjectLength = 200;
    private const int LabelLength = 40;
    private const int ValueLength = 200;
    private const int PerHour = 10;

    private readonly JsonFile<HelpSettings> file = folder.Json<HelpSettings>("help-requests.json", JsonStyle.Indented);
    private readonly Dictionary<string, Queue<DateTimeOffset>> sent = [];

    // --- settings ---

    public HelpSettings Read()
    {
        lock (file.Gate)
        {
            return file.Read();
        }
    }

    /// <summary>what the client needs to know to show it</summary>
    public object ForClient(DevicePolicy policy) => new { on = policy.Help, text = Read().Text, pictures = policy.Pictures };

    /// <summary>the settings page</summary>
    public object View()
    {
        var settings = Read();
        return new
        {
            text = settings.Text,
            to = Destinations(settings),
            alert = settings.Alert,
            subject = settings.Subject,
            details = settings.Details,
            notifications = channels.Picks().Select(c => new { id = c.Id, name = c.Name, kind = c.Kind, where = c.Where }),
        };
    }

    /// <summary>save what the page sent, null fields stay as they are. The answer is what's wrong, or null</summary>
    public string? Save(HelpSettingsForm form)
    {
        if (form.Text is { Length: > TextLength })
        {
            return $"How to reach IT is {TextLength} characters at most.";
        }

        if (form.Subject is not null && (string.IsNullOrWhiteSpace(form.Subject) || form.Subject.Length > SubjectLength))
        {
            return $"The subject needs some words, {SubjectLength} characters at most.";
        }

        if (form.To is not null && !form.To.All(channels.Known))
        {
            return "That notification is gone. Open Help requests again and pick another.";
        }

        lock (file.Gate)
        {
            var settings = file.Read();
            settings.Text = form.Text?.Trim() ?? settings.Text;
            settings.To = form.To?.Distinct().ToList() ?? settings.To;
            settings.Alert = form.Alert ?? settings.Alert;
            settings.Subject = form.Subject?.Trim() ?? settings.Subject;
            settings.Details = form.Details ?? settings.Details;
            file.Save(settings);
        }

        return null;
    }

    // --- requests ---

    /// <summary>pass a request on. The answer is what to tell the person who asked, null when it went out</summary>
    public async Task<string?> Send(Client from, HelpForm form, DevicePolicy policy, CancellationToken stop)
    {
        if (!policy.Help)
        {
            return "Ask IT for help is turned off. Contact your IT team another way.";
        }

        var title = OneLine(form.Title, TitleLength);
        if (title.Length == 0)
        {
            return "Add a title so IT knows what it's about.";
        }

        var settings = Read();
        var destinations = Destinations(settings);
        if (destinations.Count == 0)
        {
            return "Your IT team hasn't set up where help requests go yet. Contact them another way.";
        }

        if (!TakeTurn(from.Id))
        {
            return "This computer has sent a lot of requests in the last hour. Try again later, or contact your IT team another way.";
        }

        var user = OneLine(form.User, Clients.MaxText);
        if (user.Length == 0)
        {
            user = from.User ?? "Someone";
        }

        var pictures = policy.Pictures == "never" ? [] : ReadPictures(form.Pictures ?? []);
        var note = new MailNote(
            FillSubject(settings.Subject, title, from.Computer, user),
            "warn",
            Facts(from, form, title, user, settings.Details, pictures.Count),
            Files: pictures);

        var failed = settings.Alert
            ? (await alerts.Send("help.request", note, destinations, stop)).Failed
            : await SendTo(destinations, note, stop);

        return failed.Count == destinations.Count
            ? "Your request couldn't be sent to your IT team. Try again in a few minutes, or contact them another way."
            : null;
    }

    /// <summary>a made-up request from this server. The answer is what went wrong, or null</summary>
    public async Task<string?> Test(string by, CancellationToken stop)
    {
        const string Title = "A test help request";

        var settings = Read();
        var destinations = Destinations(settings);
        if (destinations.Count == 0)
        {
            return "Pick where help requests go first.";
        }

        List<(string Label, string Value)> facts =
        [
            ("Title", Title),
            ("Asked by", by),
            ("Computer", Environment.MachineName),
            ("What they wrote", "Sent from Settings, Help requests, to check it reaches you."),
        ];
        var note = new MailNote(FillSubject(settings.Subject, Title, Environment.MachineName, by), "test", facts);

        var failed = await SendTo(destinations, note, stop);
        return failed.Count == 0 ? null : string.Join(" · ", failed);
    }

    private List<string> Destinations(HelpSettings settings) => [.. settings.To.Where(channels.Known)];

    private async Task<List<string>> SendTo(List<string> destinations, MailNote note, CancellationToken stop)
    {
        var failed = new List<string>();
        foreach (var id in destinations)
        {
            if (await channels.Send(id, note, stop) is { } problem)
            {
                failed.Add($"{channels.Name(id)}: {problem}");
            }
        }

        return failed;
    }

    // a stuck button or a script shouldn't flood the help desk
    private bool TakeTurn(string clientId)
    {
        lock (sent)
        {
            if (!sent.TryGetValue(clientId, out var times))
            {
                times = new Queue<DateTimeOffset>();
                sent[clientId] = times;
            }

            var now = clock.GetUtcNow();
            while (times.Count > 0 && now - times.Peek() > TimeSpan.FromHours(1))
            {
                times.Dequeue();
            }

            if (times.Count >= PerHour)
            {
                return false;
            }

            times.Enqueue(now);
            return true;
        }
    }

    // --- what the message says ---

    private static List<(string Label, string Value)> Facts(
        Client from,
        HelpForm form,
        string title,
        string user,
        bool withDetails,
        int pictures)
    {
        // the name comes from Devices, the client could send any
        List<(string Label, string Value)> facts = [("Title", title), ("Asked by", user), ("Computer", from.Computer)];

        var detail = (form.Detail ?? "").Trim();
        if (detail.Length > 0)
        {
            facts.Add(("What they wrote", detail.Length > DetailLength ? detail[..DetailLength] : detail));
        }

        if (withDetails)
        {
            facts.AddRange((form.Facts ?? [])
                .Select(f => (Label: OneLine(f.Label, LabelLength), Value: OneLine(f.Value, ValueLength)))
                .Where(f => f.Label.Length > 0 && f.Value.Length > 0 && f.Label != "Computer name"));
        }

        if (pictures > 0)
        {
            facts.Add(("Pictures", pictures == 1 ? "One screen, attached" : $"{pictures} screens, attached"));
        }

        return facts;
    }

    private static List<MailFile> ReadPictures(List<HelpPicture> pictures)
    {
        var files = new List<MailFile>();
        var number = 0;
        foreach (var picture in pictures.Take(MostPictures))
        {
            number++;
            if (ReadPicture(picture, number) is { } file)
            {
                files.Add(file);
            }
        }

        return files;
    }

    private static MailFile? ReadPicture(HelpPicture picture, int number)
    {
        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(picture.Data ?? "");
        }
        catch (FormatException)
        {
            return null;
        }

        if (bytes.Length > PictureBytes)
        {
            return null;
        }

        // go by the first bytes, not by what the client calls it
        return bytes switch
        {
            [0x89, 0x50, 0x4E, 0x47, ..] => new MailFile($"Screen {number}.png", "image/png", bytes),
            [0xFF, 0xD8, 0xFF, ..] => new MailFile($"Screen {number}.jpg", "image/jpeg", bytes),
            _ => null,
        };
    }

    private static string FillSubject(string template, string title, string computer, string user)
    {
        var subject = string.IsNullOrWhiteSpace(template) ? DefaultSubject : template;
        var filled = subject
            .Replace("{title}", title)
            .Replace("{computer}", computer)
            .Replace("{user}", user);
        return OneLine(filled, FilledSubjectLength);
    }

    // a line break in a subject line could add mail headers
    private static string OneLine(string? text, int longest)
    {
        var line = string.Concat((text ?? "").Select(c => char.IsControl(c) ? ' ' : c)).Trim();
        return line.Length > longest ? line[..longest].TrimEnd() : line;
    }
}
