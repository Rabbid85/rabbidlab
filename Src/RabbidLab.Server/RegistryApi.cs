using System.Text;
using RabbidLab.Shared;

namespace RabbidLab.Server;

/// <summary>no Name means (Default), Fresh means it can't be there yet</summary>
public sealed record RegValueForm(
    string? Path,
    string? Name,
    string? Type,
    string? Data,
    bool Fresh = false);

/// <summary>Path is the key it sits in, Name the key or value, To the new name</summary>
public sealed record RegForm(string? What, string? Path, string? Name, string? To);

/// <summary>the .reg text we handed out when a key was deleted</summary>
public sealed record RegImportForm(string? Text);

/// <summary>what a value was before, so the page can undo it</summary>
public sealed record RegWas(string Type, string Data);

/// <summary>Registry on the Tools tab, the client never opens SAM or SECURITY</summary>
public static class RegistryApi
{
    private const int MaxData = 4000;
    private const int MaxLogged = 200;
    private const int MaxImport = 1536 * 1024;
    private const string ExportHeader = "Windows Registry Editor Version 5.00";
    private static readonly string[] Types = ["REG_SZ", "REG_EXPAND_SZ", "REG_DWORD", "REG_QWORD", "REG_MULTI_SZ", "REG_BINARY"];
    private static readonly string[] Changes = ["newkey", "renamekey", "deletekey", "renamevalue", "deletevalue"];

    public static void MapRegistryApi(this WebApplication app)
    {
        app.MapGet("/api/clients/{id}/tools/registry", List);
        app.MapPost("/api/clients/{id}/tools/registry/set", SetValue);
        app.MapPost("/api/clients/{id}/tools/registry/do", Change);
        app.MapGet("/api/clients/{id}/tools/registry/export", Export);
        app.MapPost("/api/clients/{id}/tools/registry/import", Import);
    }

    private static async Task<IResult> List(string id, string? path, HttpContext context, Tools tools)
    {
        var order = new AccountOrder { Action = AccountOrder.RegKeys, Name = path?.Trim() ?? "" };
        var (answer, refused) = await tools.On(id, context, Tool.Registry).Read(order);
        if (refused is not null)
        {
            return refused;
        }

        var keys = Tools.Rows(answer!, 5).Where(row => row[0] == "k").Select(row => new
        {
            name = row[1],
            keys = Tools.Number(row[2]),
            values = Tools.Number(row[3]),
            who = row[4] == "secret" ? "" : row[4],
            secret = row[4] == "secret",
        });
        var values = Tools.Rows(answer!, 4).Where(row => row[0] == "v").Select(row => new
        {
            name = row[1],
            type = row[2],
            data = row[3],
        });
        return Results.Ok(new
        {
            path = answer!.Detail ?? "",
            more = answer.More,
            keys,
            values,
        });
    }

    private static async Task<IResult> SetValue(string id, RegValueForm form, HttpContext context, Tools tools)
    {
        const string action = "tools.registry.set";

        var path = form.Path?.Trim() ?? "";
        var name = form.Name ?? "";
        var data = form.Data ?? "";
        if (path.Length is 0 or > 1000 || name.Length > 255 || !Types.Contains(form.Type) || data.Length > MaxData)
        {
            return Results.BadRequest(new { error = "Select a key, a value name and its type, and enter its data." });
        }

        var order = new AccountOrder
        {
            Action = AccountOrder.RegSet,
            Name = path,
            Query = name,
            Space = form.Type,
            Description = data,
            FullName = form.Fresh ? "new" : null,
        };
        var shownName = ValueName(name);
        var computer = tools.On(id, context, Tool.Registry);
        var (answer, refused) = await computer.Change(order, why =>
            computer.LogFailure(action, $"Could not set {shownName} on {computer.Name}", $"{path}: {why}"));
        if (refused is not null)
        {
            return refused;
        }

        var was = ValueBefore(answer!);
        var now = $"{form.Type} {Shorten(answer!.Detail ?? data)}";
        if (was is null)
        {
            computer.Log(action, $"Made {shownName} on {computer.Name}", $"{path}: {now}");
        }
        else
        {
            computer.Log(action, $"Set {shownName} on {computer.Name}", $"{path}: {was.Type} {Shorten(was.Data)} to {now}");
        }

        computer.Note("Registry value set", $"{path}\\{shownName}");
        return Results.Ok(new { was, data = answer.Detail });
    }

    private static async Task<IResult> Change(string id, RegForm form, HttpContext context, Tools tools)
    {
        var path = form.Path?.Trim() ?? "";
        var name = form.Name ?? "";
        var newName = form.To?.Trim() ?? "";
        if (!Changes.Contains(form.What) || path.Length is 0 or > 1000 || name.Length > 255 || newName.Length > 255)
        {
            return Results.BadRequest(new { error = "Select a key or a value, and what to do with it." });
        }

        var shownName = form.What is "renamevalue" or "deletevalue" ? ValueName(name) : name;
        var title = form.What switch
        {
            "newkey" => $"Made the key {shownName}",
            "renamekey" => $"Renamed the key {shownName} to {newName}",
            "deletekey" => $"Deleted the key {shownName}",
            "renamevalue" => $"Renamed the value {shownName} to {newName}",
            _ => $"Deleted the value {shownName}",
        };

        var action = $"tools.registry.{form.What}";
        var order = new AccountOrder
        {
            Action = AccountOrder.RegDo,
            Name = path,
            Query = name,
            Space = form.What,
            FullName = newName,
        };
        var computer = tools.On(id, context, Tool.Registry);
        var (answer, refused) = await computer.Change(order, why =>
            computer.LogFailure(action, $"Could not change {shownName} on {computer.Name}", $"{path}: {why}"));
        if (refused is not null)
        {
            return refused;
        }

        var was = ValueBefore(answer!);
        computer.Log(action, $"{title} on {computer.Name}", was is null ? path : $"{path}: was {was.Type} {Shorten(was.Data)}");
        computer.Note("Registry changed", $"{title} in {path}");
        return Results.Ok(new
        {
            was,
            kept = form.What == "deletekey" ? answer!.Detail : null,
            path = form.What == "newkey" ? answer!.Detail : null,
        });
    }

    private static async Task<IResult> Export(string id, string? path, HttpContext context, Tools tools)
    {
        var key = path?.Trim() ?? "";
        var order = new AccountOrder { Action = AccountOrder.RegExport, Name = key };
        var computer = tools.On(id, context, Tool.Registry);
        var (answer, refused) = await computer.Read(order);
        if (refused is not null)
        {
            return refused;
        }

        computer.Log("tools.registry.export", $"Exported a registry key from {computer.Name}", key);

        // regedit wants UTF-16 with the byte order mark
        byte[] file = [.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes(answer!.Detail ?? "")];
        return Results.File(file, "text/plain", $"{FilesApi.NameOf(key)}.reg");
    }

    // Undo for a deleted key
    private static async Task<IResult> Import(string id, RegImportForm form, HttpContext context, Tools tools)
    {
        const string action = "tools.registry.import";

        var text = form.Text ?? "";
        if (!text.StartsWith(ExportHeader, StringComparison.Ordinal) || text.Length > MaxImport)
        {
            return Results.BadRequest(new { error = "That is not a registry export." });
        }

        var firstKey = text.Split('\n').Select(line => line.Trim()).FirstOrDefault(line => line.StartsWith('['));
        var key = firstKey?.Trim('[', ']') ?? "the registry";

        var order = new AccountOrder { Action = AccountOrder.RegImport, Description = text };
        var computer = tools.On(id, context, Tool.Registry);
        var (_, refused) = await computer.Change(order, why =>
            computer.LogFailure(action, $"Could not put back {key} on {computer.Name}", why));
        if (refused is not null)
        {
            return refused;
        }

        computer.Log(action, $"Put back {FilesApi.NameOf(key)} on {computer.Name}", key);
        computer.Note("Registry key put back", key);
        return Results.Ok(new { done = true });
    }

    private static string ValueName(string name) => name.Length == 0 ? "(Default)" : name;

    private static RegWas? ValueBefore(AccountAnswer answer) =>
        Tools.Rows(answer, 2).FirstOrDefault() is { } row ? new RegWas(row[0], row[1]) : null;

    private static string Shorten(string text) => text.Length > MaxLogged ? text[..MaxLogged] + "…" : text;
}
