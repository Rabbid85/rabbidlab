using System.Globalization;
using System.Security.Cryptography;
using Microsoft.Net.Http.Headers;
using RabbidLab.Shared;

namespace RabbidLab.Server;

/// <summary>
/// The Files tool on a computer in Devices (the client's Files.cs, as SYSTEM): a folder's contents, a file downloaded or
/// uploaded a piece at a time down the client's open request, and New folder, Rename and Delete. Browsing is a read. A
/// download is recorded with its size and SHA-256; an upload or a change takes a fresh confirmation (Confirm.cs) and is
/// recorded the same way. Its own permission, by the computer's tier (ToolsApi.Check).
/// </summary>
public static class FilesApi
{
    public const long MostUpload = 1024L * 1024 * 1024;
    public const long MostDownload = 2048L * 1024 * 1024;
    private const int Piece = 1024 * 1024;
    private static readonly char[] Bad = ['\\', '/', ':', '*', '?', '"', '<', '>', '|'];

    public static void MapFilesApi(this WebApplication app)
    {
        // A folder's contents, or with no path the computer's drives.
        app.MapGet("/api/clients/{id}/tools/files", async (string id, string? path, HttpContext context, Clients clients, ClientCommands commands) =>
        {
            var at = path?.Trim() ?? "";
            var (_, answer, refused) = await ToolsApi.Ask(context, id, Permissions.Files, false, new AccountOrder { Action = AccountOrder.Files, Name = at }, clients, commands, from: ToolsApi.MoreFrom);
            if (refused is not null)
            {
                return refused;
            }
            var rows = answer!.Rows ?? [];
            return at.Length == 0
                ? Results.Ok(new { path = "", drives = rows.Where(r => r.Count >= 6).Select(r => new { name = r[0], size = Whole(r[2]), free = Whole(r[3]), label = r[4], usb = r[5] == "usb" }) })
                : Results.Ok(new
                {
                    path = answer.Detail ?? at, more = answer.More,
                    items = rows.Where(r => r.Count >= 6).Select(r => new { name = r[0], dir = r[1] == "dir", size = Whole(r[2]), modified = r[3], hidden = r[4] == "1", system = r[5] == "1" }),
                });
        });

        // A file, streamed to the browser as the computer sends it, a piece at a time. Cut off (not a short file) if a piece fails.
        app.MapGet("/api/clients/{id}/tools/files/download", async (string id, string? path, HttpContext context, Clients clients, ClientCommands commands, ActivityLog log, DeviceActivity activity) =>
        {
            var file = path?.Trim() ?? "";
            if (file.Length is < 4 or > 1000)
            {
                return Results.BadRequest(new { error = "Select a file to download." });
            }
            var (c, piece, refused) = await ToolsApi.Ask(context, id, Permissions.Files, false, Read(file, 0), clients, commands, from: ToolsApi.MoreFrom);
            if (refused is not null)
            {
                return refused;
            }
            var total = piece!.Total ?? 0;
            if (total > MostDownload)
            {
                return Results.BadRequest(new { error = $"Files over {MostDownload / 1048576:N0} MB are not downloaded here. Copy it with a script instead." });
            }
            var name = NameOf(file);
            context.Response.ContentType = "application/octet-stream";
            context.Response.Headers.ContentDisposition = new ContentDispositionHeaderValue("attachment") { FileNameStar = name }.ToString();
            context.Response.ContentLength = total;
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long sent = 0;
            while (true)
            {
                var bytes = Convert.FromBase64String(piece!.Detail ?? "");
                if (piece.Total != total || sent + bytes.Length > total)
                {
                    log.Record(context, "clients", "tools.file.download", $"Could not download {name} from {c!.Computer}", "failed", $"{file} changed while it was downloading.");
                    context.Abort();
                    return Results.Empty;
                }
                await context.Response.Body.WriteAsync(bytes, context.RequestAborted);
                hash.AppendData(bytes);
                sent += bytes.Length;
                if (sent >= total || bytes.Length == 0)
                {
                    break;
                }
                (_, piece, refused) = await ToolsApi.Ask(context, id, Permissions.Files, false, Read(file, sent), clients, commands, from: ToolsApi.MoreFrom);
                if (refused is not null)
                {
                    log.Record(context, "clients", "tools.file.download", $"Could not download {name} from {c!.Computer}", "failed", $"{file} stopped at {Size(sent)} of {Size(total)}.");
                    context.Abort();
                    return Results.Empty;
                }
            }
            var sum = Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
            log.Record(context, "clients", "tools.file.download", $"Downloaded {name} from {c!.Computer}", "ok", $"{file}, {Size(total)}, SHA-256 {sum}");
            activity.Note(c.Id, DeviceActivity.Task, "File downloaded", $"{file} ({Size(total)}).", ToolsApi.By(context));
            return Results.Empty;
        });

        // A file sent up as the body (up to 1 GB), handed to the computer a piece at a time. Checked before any of it is read.
        app.MapPost("/api/clients/{id}/tools/files/upload", async (string id, string? folder, string? name, bool? replace, HttpContext context, Clients clients, ClientCommands commands, ActivityLog log,
            DeviceActivity activity) =>
        {
            var dir = folder?.Trim().TrimEnd('\\') ?? "";
            var file = name?.Trim() ?? "";
            if (dir.Length < 2 || !Named(file))
            {
                return Results.BadRequest(new { error = "Choose a folder and a file name without \\ / : * ? \" < > |." });
            }
            if (context.Request.ContentLength is not { } length || length > MostUpload)
            {
                return Results.BadRequest(new { error = $"Upload files of up to {MostUpload / 1048576:N0} MB here." });
            }
            var (c, refused) = ToolsApi.Check(context, id, Permissions.Files, true, clients, commands, ToolsApi.MoreFrom);
            if (refused is not null)
            {
                return refused;
            }
            if (context.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
            {
                limit.MaxRequestBodySize = MostUpload;
            }
            var target = $"{dir}\\{file}";
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buffer = new byte[Piece];
            long sent = 0;
            while (true)
            {
                var got = await Fill(context.Request.Body, buffer, context.RequestAborted);
                var last = got == 0 || sent + got >= length;
                var order = new AccountOrder
                {
                    Action = AccountOrder.FileWrite, Name = target, Query = sent.ToString(CultureInfo.InvariantCulture), Description = Convert.ToBase64String(buffer, 0, got),
                    Space = last ? "last" : null, FullName = replace == true ? "replace" : null,
                };
                var (_, _, wrong) = await ToolsApi.Ask(context, id, Permissions.Files, true, order, clients, commands, why =>
                    log.Record(context, "clients", "tools.file.upload", $"Could not upload {file} to {why.Computer}", "failed", $"{target}: {why.Why}"), ToolsApi.MoreFrom);
                if (wrong is not null)
                {
                    return wrong;
                }
                hash.AppendData(buffer, 0, got);
                sent += got;
                if (last)
                {
                    break;
                }
            }
            var sum = Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
            log.Record(context, "clients", "tools.file.upload", $"Uploaded {file} to {c!.Computer}", "ok", $"{target}, {Size(sent)}, SHA-256 {sum}");
            activity.Note(c.Id, DeviceActivity.Task, "File uploaded", $"{target} ({Size(sent)}).", ToolsApi.By(context));
            return Results.Ok(new { path = target, size = sent });
        });

        // New folder, Rename and Delete.
        app.MapPost("/api/clients/{id}/tools/files/do", async (string id, FileForm form, HttpContext context, Clients clients, ClientCommands commands, ActivityLog log, DeviceActivity activity) =>
        {
            var what = form.What ?? "";
            var path = form.Path?.Trim() ?? "";
            var named = form.Name?.Trim() ?? "";
            if (what is not ("mkdir" or "rename" or "delete") || path.Length is < 2 or > 1000 || (what != "delete" && !Named(named)))
            {
                return Results.BadRequest(new { error = "Choose a file or folder, and a name without \\ / : * ? \" < > |." });
            }
            var (title, said) = what switch
            {
                "mkdir" => ($"Made the folder {named}", $"{path}\\{named}".Replace("\\\\", "\\")),
                "rename" => ($"Renamed {NameOf(path)} to {named}", path),
                _ => ($"Deleted {NameOf(path)}", path),
            };
            var (c, answer, refused) = await ToolsApi.Ask(context, id, Permissions.Files, true, new AccountOrder { Action = AccountOrder.FileDo, Name = path, Space = what, Query = named }, clients, commands,
                why => log.Record(context, "clients", $"tools.file.{what}", $"Could not change {NameOf(path)} on {why.Computer}", "failed", $"{said}: {why.Why}"), ToolsApi.MoreFrom);
            if (refused is not null)
            {
                return refused;
            }
            log.Record(context, "clients", $"tools.file.{what}", $"{title} on {c!.Computer}", "ok", said);
            activity.Note(c.Id, DeviceActivity.Task, what switch { "mkdir" => "Folder made", "rename" => "File renamed", _ => "File deleted" }, said, ToolsApi.By(context));
            return Results.Ok(new { path = answer!.Detail ?? said });
        });
    }

    private static AccountOrder Read(string file, long at) => new() { Action = AccountOrder.FileRead, Name = file, Query = at.ToString(CultureInfo.InvariantCulture) };

    // The last part of a Windows path, whatever the server's own separators.
    internal static string NameOf(string path) => path.TrimEnd('\\', '/').Split('\\', '/').LastOrDefault(p => p.Length > 0) ?? path;

    internal static bool Named(string name) => name.Length is > 0 and <= 255 && name.IndexOfAny(Bad) < 0 && !name.Any(char.IsControl) && name.Trim() is not ("." or "..") && name == name.TrimEnd(' ', '.');

    internal static string Size(long bytes) => bytes switch
    {
        >= 1L << 30 => $"{bytes / (double) (1L << 30):0.0} GB",
        >= 1L << 20 => $"{bytes / (double) (1L << 20):0.0} MB",
        >= 1024 => $"{bytes / 1024.0:0} KB",
        _ => $"{bytes} bytes",
    };

    private static async Task<int> Fill(Stream body, byte[] buffer, CancellationToken stop)
    {
        var got = 0;
        while (got < buffer.Length)
        {
            var n = await body.ReadAsync(buffer.AsMemory(got), stop);
            if (n == 0)
            {
                break;
            }
            got += n;
        }
        return got;
    }

    private static long Whole(string text) => long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0;
}

/// <summary>mkdir, rename or delete; the path it works on; the new folder's name or the new name.</summary>
public sealed record FileForm(string? What, string? Path, string? Name);
