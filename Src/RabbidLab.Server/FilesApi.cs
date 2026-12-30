using System.Globalization;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Net.Http.Headers;
using RabbidLab.Shared;

namespace RabbidLab.Server;

/// <summary>mkdir, rename or delete, Name is the new folder or the new name</summary>
public sealed record FileForm(string? What, string? Path, string? Name);

/// <summary>Files on the Tools tab, big files go across in 1 MB pieces</summary>
public static class FilesApi
{
    private const int Megabyte = 1024 * 1024;
    private const long MaxUpload = 1024L * Megabyte;
    private const long MaxDownload = 2048L * Megabyte;
    private static readonly char[] NotInNames = ['\\', '/', ':', '*', '?', '"', '<', '>', '|'];

    public static void MapFilesApi(this WebApplication app)
    {
        app.MapGet("/api/clients/{id}/tools/files", List);
        app.MapGet("/api/clients/{id}/tools/files/download", Download);
        app.MapPost("/api/clients/{id}/tools/files/upload", Upload);
        app.MapPost("/api/clients/{id}/tools/files/do", Change);
    }

    /// <summary>last part of a Windows path</summary>
    public static string NameOf(string path) =>
        path.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? path;

    // no path means the drives
    private static async Task<IResult> List(string id, string? path, HttpContext context, Tools tools)
    {
        var folder = path?.Trim() ?? "";
        var order = new AccountOrder { Action = AccountOrder.Files, Name = folder };
        var (answer, refused) = await tools.On(id, context, Tool.Files).Read(order);
        if (refused is not null)
        {
            return refused;
        }

        var rows = Tools.Rows(answer!, 6);
        if (folder.Length == 0)
        {
            var drives = rows.Select(row => new
            {
                name = row[0],
                size = Tools.Number(row[2]) ?? 0,
                free = Tools.Number(row[3]) ?? 0,
                label = row[4],
                usb = row[5] == "usb",
            });
            return Results.Ok(new { path = "", drives });
        }

        var items = rows.Select(row => new
        {
            name = row[0],
            dir = row[1] == "dir",
            size = Tools.Number(row[2]) ?? 0,
            modified = row[3],
            hidden = row[4] == "1",
            system = row[5] == "1",
        });
        return Results.Ok(new { path = answer!.Detail ?? folder, more = answer.More, items });
    }

    private static async Task<IResult> Download(string id, string? path, HttpContext context, Tools tools)
    {
        const string action = "tools.file.download";

        var file = path?.Trim() ?? "";
        if (file.Length is < 4 or > 1000)
        {
            return Results.BadRequest(new { error = "Select a file to download." });
        }

        var computer = tools.On(id, context, Tool.Files);
        var (piece, refused) = await computer.Read(ReadFrom(file, 0));
        if (refused is not null)
        {
            return refused;
        }

        var total = piece!.Total ?? 0;
        if (total > MaxDownload)
        {
            return Results.BadRequest(new { error = $"Files over {MaxDownload / Megabyte:N0} MB are not downloaded here. Copy it with a script instead." });
        }

        var name = NameOf(file);
        var disposition = new ContentDispositionHeaderValue("attachment") { FileNameStar = name };
        context.Response.Headers.ContentDisposition = disposition.ToString();
        context.Response.ContentType = "application/octet-stream";
        context.Response.ContentLength = total;

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        long sent = 0;
        while (true)
        {
            var bytes = Convert.FromBase64String(piece!.Detail ?? "");
            var ranDry = bytes.Length == 0 && sent < total;
            if (ranDry || piece.Total != total || sent + bytes.Length > total)
            {
                return GiveUp($"{file} changed while it was downloading.");
            }

            await context.Response.Body.WriteAsync(bytes, context.RequestAborted);
            hash.AppendData(bytes);
            sent += bytes.Length;
            if (sent == total)
            {
                break;
            }

            (piece, refused) = await computer.Read(ReadFrom(file, sent));
            if (refused is not null)
            {
                return GiveUp($"{file} stopped at {Size(sent)} of {Size(total)}.");
            }
        }

        computer.Log(action, $"Downloaded {name} from {computer.Name}", $"{file}, {Size(total)}, SHA-256 {Hex(hash)}");
        computer.Note("File downloaded", $"{file} ({Size(total)}).");
        return Results.Empty;

        // the headers are long gone, so cut the line or the browser keeps half a file
        IResult GiveUp(string why)
        {
            computer.LogFailure(action, $"Could not download {name} from {computer.Name}", why);
            context.Abort();
            return Results.Empty;
        }
    }

    private static async Task<IResult> Upload(string id, string? folder, string? name, bool? replace, HttpContext context, Tools tools)
    {
        const string action = "tools.file.upload";

        var directory = folder?.Trim().TrimEnd('\\') ?? "";
        var file = name?.Trim() ?? "";
        if (directory.Length < 2 || !IsFileName(file))
        {
            return Results.BadRequest(new { error = "Choose a folder and a file name without \\ / : * ? \" < > |." });
        }

        if (context.Request.ContentLength is not { } length || length > MaxUpload)
        {
            return Results.BadRequest(new { error = $"Upload files of up to {MaxUpload / Megabyte:N0} MB here." });
        }

        var computer = tools.On(id, context, Tool.Files);
        if (computer.Refuse(change: true) is { } notAllowed)
        {
            return notAllowed;
        }

        if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
        {
            limit.MaxRequestBodySize = MaxUpload;
        }

        var target = $"{directory}\\{file}";
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[Megabyte];
        long sent = 0;
        var isLast = false;
        while (!isLast)
        {
            var count = await context.Request.Body.ReadAtLeastAsync(
                buffer,
                buffer.Length,
                throwOnEndOfStream: false,
                context.RequestAborted);
            isLast = count == 0 || sent + count >= length;

            var order = new AccountOrder
            {
                Action = AccountOrder.FileWrite,
                Name = target,
                Query = sent.ToString(CultureInfo.InvariantCulture),
                Description = Convert.ToBase64String(buffer, 0, count),
                Space = isLast ? "last" : null,
                FullName = replace == true ? "replace" : null,
            };

            string? problem = null;
            var (_, refused) = await computer.Continue(order, why => problem = why);
            if (refused is not null)
            {
                problem ??= $"stopped at {Size(sent)} of {Size(length)}.";
                computer.LogFailure(action, $"Could not upload {file} to {computer.Name}", $"{target}: {problem}");
                return refused;
            }

            hash.AppendData(buffer, 0, count);
            sent += count;
        }

        computer.Log(action, $"Uploaded {file} to {computer.Name}", $"{target}, {Size(sent)}, SHA-256 {Hex(hash)}");
        computer.Note("File uploaded", $"{target} ({Size(sent)}).");
        return Results.Ok(new { path = target, size = sent });
    }

    private static async Task<IResult> Change(string id, FileForm form, HttpContext context, Tools tools)
    {
        var path = form.Path?.Trim() ?? "";
        var newName = form.Name?.Trim() ?? "";
        var isKnown = form.What is "mkdir" or "rename" or "delete";
        if (!isKnown || path.Length is < 2 or > 1000 || (form.What != "delete" && !IsFileName(newName)))
        {
            return Results.BadRequest(new { error = "Choose a file or folder, and a name without \\ / : * ? \" < > |." });
        }

        var name = NameOf(path);
        var changed = form.What == "mkdir" ? $"{path.TrimEnd('\\')}\\{newName}" : path;
        var (title, heading) = form.What switch
        {
            "mkdir" => ($"Made the folder {newName}", "Folder made"),
            "rename" => ($"Renamed {name} to {newName}", "File renamed"),
            _ => ($"Deleted {name}", "File deleted"),
        };

        var action = $"tools.file.{form.What}";
        var order = new AccountOrder
        {
            Action = AccountOrder.FileDo,
            Name = path,
            Space = form.What,
            Query = newName,
        };
        var computer = tools.On(id, context, Tool.Files);
        var (answer, refused) = await computer.Change(order, why =>
            computer.LogFailure(action, $"Could not change {name} on {computer.Name}", $"{changed}: {why}"));
        if (refused is not null)
        {
            return refused;
        }

        computer.Log(action, $"{title} on {computer.Name}", changed);
        computer.Note(heading, changed);
        return Results.Ok(new { path = answer!.Detail ?? changed });
    }

    private static AccountOrder ReadFrom(string file, long position) => new()
    {
        Action = AccountOrder.FileRead,
        Name = file,
        Query = position.ToString(CultureInfo.InvariantCulture),
    };

    // Windows drops a trailing dot or space by itself, then the file isn't where we said
    private static bool IsFileName(string name) =>
        name.Length is > 0 and <= 255
        && name.IndexOfAny(NotInNames) < 0
        && !name.Any(char.IsControl)
        && name == name.TrimEnd(' ', '.');

    private static string Hex(IncrementalHash hash) => Convert.ToHexStringLower(hash.GetHashAndReset());

    private static string Size(long bytes) => bytes switch
    {
        >= 1L << 30 => $"{bytes / (double) (1L << 30):0.0} GB",
        >= 1L << 20 => $"{bytes / (double) (1L << 20):0.0} MB",
        >= 1024 => $"{bytes / 1024.0:0} KB",
        _ => $"{bytes} bytes",
    };
}
