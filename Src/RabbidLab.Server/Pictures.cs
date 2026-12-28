using System.Text.Json;
using System.Text.RegularExpressions;

namespace RabbidLab.Server;

/// <summary>Each person's picture: where it comes from, and their own when they chose one.</summary>
public sealed class PicturesFile
{
    public Dictionary<string, PictureOf> People { get; set; } = [];
}

public sealed class PictureOf
{
    /// <summary>"cloud" (their Microsoft 365 picture), "own" or "none". Not set: cloud while Microsoft cloud is connected, otherwise none.</summary>
    public string? Source { get; set; }

    /// <summary>Their own picture, as a data URL.</summary>
    public string? Own { get; set; }
}

public sealed record PictureForm(string? Source, string? Picture);

/// <summary>Per-person pictures (pictures.json). A person only ever reads their own, signed in; the browser they signed in on keeps a copy for its sign-in page, so nothing here answers a visitor who has not signed in.</summary>
public sealed partial class Pictures(DataFolder folder, MicrosoftCloud cloud, TimeProvider clock)
{
    public const int Bytes = 96 * 1024;
    private static readonly string[] Kinds = ["data:image/png;base64,", "data:image/jpeg;base64,"];
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private readonly JsonFile<PicturesFile> file = folder.Json<PicturesFile>("pictures.json", Json);
    private readonly Dictionary<string, (string? Picture, DateTime Until)> fromCloud = [];

    [GeneratedRegex("^[A-Za-z0-9._-]{1,64}$")]
    private static partial Regex AccountName();

    public PictureOf Of(string person)
    {
        lock (file.Gate)
        {
            return file.Read().People.TryGetValue(person, out var p) ? new PictureOf { Source = p.Source, Own = p.Own } : new PictureOf();
        }
    }

    /// <summary>Where this person's picture comes from now.</summary>
    public string SourceOf(PictureOf p) => p.Source is "own" or "none" || (p.Source == "cloud" && cloud.Connected) ? p.Source : cloud.Connected ? "cloud" : "none";

    /// <summary>A PNG or JPEG as a data URL, told by its first bytes, no larger than Bytes. Null when it is not one.</summary>
    public static string? Clean(string? picture)
    {
        var kind = Kinds.FirstOrDefault(k => picture?.StartsWith(k, StringComparison.Ordinal) == true);
        if (kind is null)
        {
            return null;
        }
        var data = picture![kind.Length..];
        var bytes = new byte[data.Length];
        if (data.Length > Bytes * 4 / 3 + 4 || !Convert.TryFromBase64String(data, bytes, out var n) || n > Bytes || n < 8)
        {
            return null;
        }
        var png = bytes.AsSpan(0, 8).SequenceEqual<byte>([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var jpeg = bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF;
        return (kind == Kinds[0] && png) || (kind == Kinds[1] && jpeg) ? picture : null;
    }

    public void Set(string person, string? source, string? picture)
    {
        if (source is not ("cloud" or "own" or "none"))
        {
            throw new ToolProblem("Choose where your picture comes from.");
        }
        if (source == "cloud" && !cloud.Connected)
        {
            throw new ToolProblem("Microsoft cloud is not connected, so there is no Microsoft 365 picture to use.");
        }
        lock (file.Gate)
        {
            var people = new Dictionary<string, PictureOf>(file.Read().People);
            var mine = people.TryGetValue(person, out var had) ? new PictureOf { Source = had.Source, Own = had.Own } : new PictureOf();
            if (picture is { Length: > 0 })
            {
                mine.Own = Clean(picture) ?? throw new ToolProblem("The picture must be a PNG or JPEG file, smaller than 96 KB once it is cropped.");
            }
            if (source == "own" && mine.Own is null)
            {
                throw new ToolProblem("Choose a picture first.");
            }
            mine.Source = source;
            people[person] = mine;
            file.Save(new PicturesFile { People = people });
        }
    }

    /// <summary>The picture this person is shown with, as a data URL, or null for none. Their Microsoft 365 picture is asked for at most every half hour.</summary>
    public async Task<string?> Shown(Who who)
    {
        var person = UserKeys.PersonOf(who);
        var mine = Of(person);
        switch (SourceOf(mine))
        {
            case "own":
                return mine.Own;
            case "cloud":
                break;
            default:
                return null;
        }
        var now = clock.GetUtcNow().UtcDateTime;
        lock (fromCloud)
        {
            if (fromCloud.TryGetValue(person, out var kept) && kept.Until > now)
            {
                return kept.Picture;
            }
        }
        string? picture = null;
        if (who.Source == "ad" && AccountName().IsMatch(who.Username) && !string.IsNullOrEmpty(who.Domain))
        {
            try
            {
                var bytes = await cloud.Photo($"{who.Username}@{who.Domain}", who.Username);
                picture = bytes is { Length: > 0 and <= Bytes } ? Clean($"{Kinds[1]}{Convert.ToBase64String(bytes)}") ?? Clean($"{Kinds[0]}{Convert.ToBase64String(bytes)}") : null;
            }
            catch (Exception e) when (e is CloudProblem or HttpRequestException or TaskCanceledException)
            {
                folder.Log.LogInformation("No Microsoft 365 picture for {Person}: {Why}", person, e.Message);
            }
        }
        lock (fromCloud)
        {
            fromCloud[person] = (picture, now.AddMinutes(30));
        }
        return picture;
    }
}

public static class PicturesApi
{
    public static void MapPictures(this WebApplication app)
    {
        static async Task<object> Read(Pictures pictures, Who who, MicrosoftCloud cloud) => new
        {
            source = pictures.SourceOf(pictures.Of(UserKeys.PersonOf(who))),
            cloud = cloud.Connected && who.Source == "ad",
            own = pictures.Of(UserKeys.PersonOf(who)).Own is not null,
            picture = await pictures.Shown(who),
        };

        // Your own picture and where it comes from, for anyone signed in. Nobody reads another person's.
        app.MapGet("/api/me/picture", async (HttpContext context, Pictures pictures, MicrosoftCloud cloud) => Results.Ok(await Read(pictures, Who.Self(context.User), cloud)));

        app.MapPost("/api/me/picture", async (PictureForm form, HttpContext context, Pictures pictures, MicrosoftCloud cloud) =>
        {
            if (Access.Refuse(context) is { } refused)
            {
                return refused;
            }
            var who = Who.Of(context.User);
            try
            {
                pictures.Set(UserKeys.PersonOf(who), form.Source, form.Picture);
                return Results.Ok(await Read(pictures, who, cloud));
            }
            catch (ToolProblem e)
            {
                return Results.BadRequest(new { error = e.Message });
            }
        });
    }
}
