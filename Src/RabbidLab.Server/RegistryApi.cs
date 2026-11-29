using System.Text;
using Microsoft.Net.Http.Headers;
using RabbidLab.Shared;

namespace RabbidLab.Server;

/// <summary>
/// The Registry tool on a computer in Devices (the client's Hives.cs, as SYSTEM, never SAM or SECURITY): a key's subkeys
/// and values, a value set, keys and values made, renamed and deleted, and a key exported as a .reg file. Reading is a
/// read. A change takes a fresh confirmation, is recorded with the old value, and answers with what was there before so
/// the page can put it back (Undo): the old value, or for a deleted key its .reg text, imported again.
/// </summary>
public static class RegistryApi
{
    private const int MostData = 4000;
    private const int MostLogged = 200;
    private static readonly string[] Types = ["REG_SZ", "REG_EXPAND_SZ", "REG_DWORD", "REG_QWORD", "REG_MULTI_SZ", "REG_BINARY"];
    private static readonly string[] Changes = ["newkey", "renamekey", "deletekey", "renamevalue", "deletevalue"];

    public static void MapRegistryApi(this WebApplication app)
    {
        app.MapGet("/api/clients/{id}/tools/registry", async (string id, string? path, HttpContext context, Clients clients, ClientCommands commands) =>
        {
            var (_, answer, refused) = await ToolsApi.Ask(context, id, Permissions.Registry, false, new AccountOrder { Action = AccountOrder.RegKeys, Name = path?.Trim() ?? "" }, clients, commands,
                from: ToolsApi.MoreFrom);
            if (refused is not null)
            {
                return refused;
            }
            var rows = answer!.Rows ?? [];
            return Results.Ok(new
            {
                path = answer.Detail ?? "", more = answer.More,
                keys = rows.Where(r => r.Count >= 5 && r[0] == "k").Select(r => new { name = r[1], keys = Count(r[2]), values = Count(r[3]), who = r[4] == "secret" ? "" : r[4], secret = r[4] == "secret" }),
                values = rows.Where(r => r.Count >= 4 && r[0] == "v").Select(r => new { name = r[1], type = r[2], data = r[3] }),
            });
        });

        // A value set, or made (fresh: it must not be there yet).
        app.MapPost("/api/clients/{id}/tools/registry/set", async (string id, RegValueForm form, HttpContext context, Clients clients, ClientCommands commands, ActivityLog log, DeviceActivity activity) =>
        {
            var path = form.Path?.Trim() ?? "";
            var name = form.Name ?? "";
            if (path.Length is 0 or > 1000 || name.Length > 255 || !Types.Contains(form.Type) || (form.Data?.Length ?? 0) > MostData)
            {
                return Results.BadRequest(new { error = "Select a key, a value name and its type, and enter its data." });
            }
            var shown = name.Length == 0 ? "(Default)" : name;
            var order = new AccountOrder { Action = AccountOrder.RegSet, Name = path, Query = name, Space = form.Type, Description = form.Data ?? "", FullName = form.Fresh ? "new" : null };
            var (c, answer, refused) = await ToolsApi.Ask(context, id, Permissions.Registry, true, order, clients, commands,
                why => log.Record(context, "clients", "tools.registry.set", $"Could not set {shown} on {why.Computer}", "failed", $"{path}: {why.Why}"), ToolsApi.MoreFrom);
            if (refused is not null)
            {
                return refused;
            }
            var was = Was(answer!);
            log.Record(context, "clients", "tools.registry.set", $"{(was is null ? "Made" : "Set")} {shown} on {c!.Computer}", "ok",
                $"{path}: {(was is null ? "" : $"{was.Type} {Cut(was.Data)} to ")}{form.Type} {Cut(answer!.Detail ?? form.Data ?? "")}");
            activity.Note(c.Id, DeviceActivity.Task, "Registry value set", $"{path}\\{shown}", ToolsApi.By(context));
            return Results.Ok(new { was, data = answer.Detail });
        });

        // A key made, renamed or deleted, or a value renamed or deleted.
        app.MapPost("/api/clients/{id}/tools/registry/do", async (string id, RegForm form, HttpContext context, Clients clients, ClientCommands commands, ActivityLog log, DeviceActivity activity) =>
        {
            var path = form.Path?.Trim() ?? "";
            var name = form.Name ?? "";
            var to = form.To?.Trim() ?? "";
            if (!Changes.Contains(form.What) || path.Length is 0 or > 1000 || name.Length > 255 || to.Length > 255)
            {
                return Results.BadRequest(new { error = "Select a key or a value, and what to do with it." });
            }
            var shown = name.Length == 0 && form.What!.EndsWith("value", StringComparison.Ordinal) ? "(Default)" : name;
            var title = form.What switch
            {
                "newkey" => $"Made the key {shown}", "renamekey" => $"Renamed the key {shown} to {to}", "deletekey" => $"Deleted the key {shown}",
                "renamevalue" => $"Renamed the value {shown} to {to}", _ => $"Deleted the value {shown}",
            };
            var (c, answer, refused) = await ToolsApi.Ask(context, id, Permissions.Registry, true, new AccountOrder { Action = AccountOrder.RegDo, Name = path, Query = name, Space = form.What, FullName = to },
                clients, commands, why => log.Record(context, "clients", $"tools.registry.{form.What}", $"Could not change {shown} on {why.Computer}", "failed", $"{path}: {why.Why}"), ToolsApi.MoreFrom);
            if (refused is not null)
            {
                return refused;
            }
            var was = Was(answer!);
            log.Record(context, "clients", $"tools.registry.{form.What}", $"{title} on {c!.Computer}", "ok", was is null ? path : $"{path}: was {was.Type} {Cut(was.Data)}");
            activity.Note(c.Id, DeviceActivity.Task, "Registry changed", $"{title} in {path}", ToolsApi.By(context));
            return Results.Ok(new { was, kept = form.What == "deletekey" ? answer!.Detail : null, path = form.What == "newkey" ? answer!.Detail : null });
        });

        // A key as a .reg file, to keep or to open in regedit elsewhere.
        app.MapGet("/api/clients/{id}/tools/registry/export", async (string id, string? path, HttpContext context, Clients clients, ClientCommands commands, ActivityLog log) =>
        {
            var key = path?.Trim() ?? "";
            var (c, answer, refused) = await ToolsApi.Ask(context, id, Permissions.Registry, false, new AccountOrder { Action = AccountOrder.RegExport, Name = key }, clients, commands, from: ToolsApi.MoreFrom);
            if (refused is not null)
            {
                return refused;
            }
            log.Record(context, "clients", "tools.registry.export", $"Exported a registry key from {c!.Computer}", "ok", key);
            context.Response.Headers.ContentDisposition = new ContentDispositionHeaderValue("attachment") { FileNameStar = $"{FilesApi.NameOf(key)}.reg" }.ToString();
            // regedit reads a version 5 file as UTF-16 with its byte order mark.
            return Results.Bytes([.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes(answer!.Detail ?? "")], "text/plain");
        });

        // A deleted key put back from the .reg text kept when it was deleted.
        app.MapPost("/api/clients/{id}/tools/registry/import", async (string id, RegImportForm form, HttpContext context, Clients clients, ClientCommands commands, ActivityLog log, DeviceActivity activity) =>
        {
            var text = form.Text ?? "";
            if (!text.StartsWith("Windows Registry Editor Version 5.00", StringComparison.Ordinal) || text.Length > 1536 * 1024)
            {
                return Results.BadRequest(new { error = "That is not a registry export." });
            }
            var first = text.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.StartsWith('['))?.Trim('[', ']') ?? "the registry";
            var (c, _, refused) = await ToolsApi.Ask(context, id, Permissions.Registry, true, new AccountOrder { Action = AccountOrder.RegImport, Description = text }, clients, commands,
                why => log.Record(context, "clients", "tools.registry.import", $"Could not put back {first} on {why.Computer}", "failed", why.Why), ToolsApi.MoreFrom);
            if (refused is not null)
            {
                return refused;
            }
            log.Record(context, "clients", "tools.registry.import", $"Put back {FilesApi.NameOf(first)} on {c!.Computer}", "ok", first);
            activity.Note(c.Id, DeviceActivity.Task, "Registry key put back", first, ToolsApi.By(context));
            return Results.Ok(new { done = true });
        });
    }

    private static RegWas? Was(AccountAnswer answer) => answer.Rows is [{ Count: >= 2 } row, ..] ? new RegWas(row[0], row[1]) : null;

    private static int? Count(string text) => int.TryParse(text, out var n) ? n : null;

    private static string Cut(string text) => text.Length > MostLogged ? text[..MostLogged] + "…" : text;
}

/// <summary>What a value was before a change: its type and data as text.</summary>
public sealed record RegWas(string Type, string Data);

/// <summary>The key, the value's name ('' the default), its type, its data as text, and Fresh when it must not be there yet.</summary>
public sealed record RegValueForm(string? Path, string? Name, string? Type, string? Data, bool Fresh = false);

/// <summary>newkey, renamekey, deletekey, renamevalue or deletevalue; the key it is in; the key's or value's name; its new name.</summary>
public sealed record RegForm(string? What, string? Path, string? Name, string? To);

/// <summary>.reg text kept when a key was deleted.</summary>
public sealed record RegImportForm(string? Text);
