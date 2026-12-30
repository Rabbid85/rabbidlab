using System.Text.RegularExpressions;

namespace RabbidLab.Server;

/// <summary>the images and the captures, kept in images.json. The WIM files are in the folder set on the Images page</summary>
public sealed partial class Images(DataFolder folder, TimeProvider clock, DeviceJobs jobs)
{
    public const int MaxName = 80;
    public const int MaxAbout = 200;
    private const int MaxFolder = 200;

    private readonly JsonFile<ImagesFile> file = folder.Json<ImagesFile>("images.json", JsonStyle.Indented);

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public string Folder
    {
        get
        {
            lock (file.Gate)
            {
                return FolderIn(file.Read());
            }
        }
    }

    private string FolderIn(ImagesFile saved) => saved.Folder ?? Path.Combine(folder.Path, "Images");

    public IReadOnlyList<WinImage> All()
    {
        lock (file.Gate)
        {
            return [.. file.Read().Images.OrderByDescending(i => i.Captured)];
        }
    }

    public WinImage? Find(string? id)
    {
        lock (file.Gate)
        {
            return file.Read().Images.FirstOrDefault(i => i.Id == id);
        }
    }

    /// <summary>where new images go from now on, empty is the data folder's own. Null means it worked</summary>
    public string? SetFolder(string? path)
    {
        var wanted = path?.Trim().TrimEnd('\\', '/') ?? "";
        if (wanted.Length > 0 && BadFolder(wanted) is { } problem)
        {
            return problem;
        }

        lock (file.Gate)
        {
            var saved = file.Read();
            saved.Folder = wanted.Length == 0 ? null : wanted;
            file.Save(saved);
        }
        return null;
    }

    private static string? BadFolder(string path)
    {
        if (path.Length > MaxFolder || !Path.IsPathFullyQualified(path + Path.DirectorySeparatorChar))
        {
            return @"Enter a full path, such as D:\Images or \\server\share.";
        }

        try
        {
            Directory.CreateDirectory(path);
            var test = Path.Combine(path, $"rabbidlab-{Guid.NewGuid():N}.tmp");
            File.WriteAllText(test, "");
            File.Delete(test);
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return $"Rabbid Lab cannot save files there: {e.Message}";
        }
    }

    // a capture's name is taken too while it runs
    private static string? BadName(ImagesFile saved, string name, string? except = null)
    {
        if (name.Length == 0)
        {
            return "Name is required.";
        }
        if (name.Length > MaxName)
        {
            return $"Names can be up to {MaxName} characters.";
        }

        var isTaken = saved.Images.Any(i => i.Id != except && SameName(i.Name, name))
            || saved.Captures.Any(c => c.State != Failed && SameName(c.Name, name));
        return isTaken ? $"An image named {name} already exists." : null;
    }

    private static bool SameName(string one, string other) => string.Equals(one, other, StringComparison.OrdinalIgnoreCase);

    /// <summary>null means it worked</summary>
    public string? Edit(string id, string name, string? about)
    {
        var description = PlainText.Trimmed(about);
        if (description?.Length > MaxAbout)
        {
            return $"The description can be up to {MaxAbout} characters.";
        }

        lock (file.Gate)
        {
            var saved = file.Read();
            EndLost(saved, capture => SameName(capture.Name, name));
            if (BadName(saved, name, id) is { } problem)
            {
                return problem;
            }
            if (saved.Images.FirstOrDefault(i => i.Id == id) is not { } image)
            {
                return "That image no longer exists.";
            }

            image.Name = name;
            image.About = description;
            file.Save(saved);
            return null;
        }
    }

    /// <summary>an image goes with its file, a capture with what arrived of it. Gives back its name</summary>
    public (string? Name, string? Problem) Delete(string id)
    {
        lock (file.Gate)
        {
            var saved = file.Read();
            var image = saved.Images.FirstOrDefault(i => i.Id == id);
            var capture = saved.Captures.FirstOrDefault(c => c.Id == id);
            if (image is null && capture is null)
            {
                return (null, "That image no longer exists.");
            }

            var path = image?.File ?? PartOf(capture!);
            if (DeleteFile(path) is { } problem)
            {
                return (null, $"The file {path} could not be deleted: {problem}");
            }

            saved.Images.RemoveAll(i => i.Id == id);
            saved.Captures.RemoveAll(c => c.Id == id);
            file.Save(saved);
            return (image?.Name ?? capture!.Name, null);
        }
    }

    private static string? DeleteFile(string path)
    {
        try
        {
            File.Delete(path);
            return null;
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return e.Message;
        }
    }

    /// <summary>a job's script without the token, whoever has that can send the image</summary>
    public static string Shown(string text) => TokenInScript().Replace(text, "{\"token\":\"(hidden)\"}");

    [GeneratedRegex("\\{\"token\":\"[0-9A-F]{64}\"\\}")]
    private static partial Regex TokenInScript();
}
