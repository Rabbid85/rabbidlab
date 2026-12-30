using System.Text.RegularExpressions;

namespace RabbidLab.Server;

/// <summary>pictures.json</summary>
public sealed class PicturesFile
{
    public Dictionary<string, PictureOf> People { get; set; } = [];
}

public sealed class PictureOf
{
    /// <summary>cloud, own or none. Null is cloud as long as Microsoft cloud is connected</summary>
    public string? Source { get; set; }

    /// <summary>their own one, as a data URL</summary>
    public string? Own { get; set; }

    public PictureOf Copy() => (PictureOf) MemberwiseClone();
}

public sealed record PictureForm(string? Source, string? Picture);

/// <summary>the picture next to somebody's name. Everybody only ever reads their own</summary>
public sealed partial class Pictures(DataFolder folder, MicrosoftCloud cloud, TimeProvider clock)
{
    public const int Bytes = 96 * 1024;

    private const string FromCloud = "cloud";
    private const string FromPerson = "own";
    private const string NoPicture = "none";
    private const string PngUrl = "data:image/png;base64,";
    private const string JpegUrl = "data:image/jpeg;base64,";
    private static readonly byte[] PngStart = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    private static readonly byte[] JpegStart = [0xFF, 0xD8, 0xFF];
    private static readonly TimeSpan KeepCloudPicture = TimeSpan.FromMinutes(30);

    private readonly JsonFile<PicturesFile> file = folder.Json<PicturesFile>("pictures.json", JsonStyle.Indented);
    private readonly Dictionary<string, (string? Picture, DateTime Until)> cloudPictures = [];

    /// <summary>a small PNG or JPEG as a data URL, null for anything else</summary>
    public static string? Clean(string? picture)
    {
        if (picture is null)
        {
            return null;
        }

        var isPng = picture.StartsWith(PngUrl, StringComparison.Ordinal);
        if (!isPng && !picture.StartsWith(JpegUrl, StringComparison.Ordinal))
        {
            return null;
        }

        var base64 = picture[(isPng ? PngUrl : JpegUrl).Length..];
        if (base64.Length > Bytes * 4 / 3 + 4)
        {
            return null;
        }

        var bytes = new byte[base64.Length];
        if (!Convert.TryFromBase64String(base64, bytes, out var size) || size is < 8 or > Bytes)
        {
            return null;
        }

        return bytes.AsSpan(0, size).StartsWith(isPng ? PngStart : JpegStart) ? picture : null;
    }

    public PictureOf Of(string person)
    {
        lock (file.Gate)
        {
            return file.Read().People.GetValueOrDefault(person)?.Copy() ?? new PictureOf();
        }
    }

    /// <summary>where it comes from right now, cloud only counts while that's connected</summary>
    public string SourceOf(PictureOf picture)
    {
        if (picture.Source is FromPerson or NoPicture)
        {
            return picture.Source;
        }

        return cloud.Connected ? FromCloud : NoPicture;
    }

    public void Set(string person, string? source, string? picture)
    {
        if (source is not (FromCloud or FromPerson or NoPicture))
        {
            throw new ToolProblem("Choose where your picture comes from.");
        }

        if (source == FromCloud && !cloud.Connected)
        {
            throw new ToolProblem("Microsoft cloud is not connected, so there is no Microsoft 365 picture to use.");
        }

        lock (file.Gate)
        {
            var theirs = Of(person);
            if (!string.IsNullOrEmpty(picture))
            {
                theirs.Own = Clean(picture) ?? throw new ToolProblem("The picture must be a PNG or JPEG file, smaller than 96 KB once it is cropped.");
            }

            if (source == FromPerson && theirs.Own is null)
            {
                throw new ToolProblem("Choose a picture first.");
            }

            theirs.Source = source;
            file.Save(new PicturesFile { People = new(file.Read().People) { [person] = theirs } });
        }
    }

    /// <summary>as a data URL, null for none</summary>
    public async Task<string?> Shown(Who who)
    {
        var person = UserKeys.PersonOf(who);
        var picture = Of(person);
        return SourceOf(picture) switch
        {
            FromPerson => picture.Own,
            FromCloud => await CloudPicture(person, who),
            _ => null,
        };
    }

    private async Task<string?> CloudPicture(string person, Who who)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        lock (cloudPictures)
        {
            if (cloudPictures.TryGetValue(person, out var kept) && kept.Until > now)
            {
                return kept.Picture;
            }
        }

        var picture = await AskCloud(person, who);
        lock (cloudPictures)
        {
            cloudPictures[person] = (picture, now + KeepCloudPicture);
        }

        return picture;
    }

    private async Task<string?> AskCloud(string person, Who who)
    {
        if (who.Source != "ad" || string.IsNullOrEmpty(who.Domain) || !AccountName().IsMatch(who.Username))
        {
            return null;
        }

        try
        {
            var bytes = await cloud.Photo($"{who.Username}@{who.Domain}", who.Username);
            if (bytes is not { Length: > 0 and <= Bytes })
            {
                return null;
            }

            var base64 = Convert.ToBase64String(bytes);
            return Clean(JpegUrl + base64) ?? Clean(PngUrl + base64);
        }
        catch (Exception e) when (e is CloudProblem or HttpRequestException or TaskCanceledException)
        {
            folder.Log.LogInformation("No Microsoft 365 picture for {Person}: {Why}", person, e.Message);
            return null;
        }
    }

    [GeneratedRegex("^[A-Za-z0-9._-]{1,64}$")]
    private static partial Regex AccountName();
}

public static class PicturesApi
{
    public static void MapPictures(this WebApplication app)
    {
        app.MapGet("/api/me/picture", ReadOwn);
        app.MapPost("/api/me/picture", Change);
    }

    private static async Task<IResult> ReadOwn(HttpContext context, Pictures pictures, MicrosoftCloud cloud) =>
        Results.Ok(await View(pictures, Who.Self(context.User), cloud));

    private static async Task<IResult> Change(PictureForm form, HttpContext context, Pictures pictures, MicrosoftCloud cloud)
    {
        if (Access.Refuse(context) is { } refused)
        {
            return refused;
        }

        var who = Who.Of(context.User);
        try
        {
            pictures.Set(UserKeys.PersonOf(who), form.Source, form.Picture);
            return Results.Ok(await View(pictures, who, cloud));
        }
        catch (ToolProblem e)
        {
            return Results.BadRequest(new { error = e.Message });
        }
    }

    private static async Task<object> View(Pictures pictures, Who who, MicrosoftCloud cloud)
    {
        var picture = pictures.Of(UserKeys.PersonOf(who));
        return new
        {
            source = pictures.SourceOf(picture),
            cloud = cloud.Connected && who.Source == "ad",
            own = picture.Own is not null,
            picture = await pictures.Shown(who),
        };
    }
}
