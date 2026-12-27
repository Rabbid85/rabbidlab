using System.Collections.Concurrent;
using System.Security.Cryptography;
using Microsoft.Net.Http.Headers;

namespace RabbidLab.Server;

public sealed record TemplateExportForm(string? File, bool Installers = true);

/// <summary>A download someone verified their identity for: used once, by them, within a minute.</summary>
public sealed class TemplateTickets(TimeProvider clock)
{
    public sealed record Ticket(string Template, string File, bool Installers, string By, DateTimeOffset Until);

    private readonly ConcurrentDictionary<string, Ticket> tickets = new();

    public string Give(string template, string file, bool installers, string by)
    {
        var now = clock.GetUtcNow();
        foreach (var old in tickets.Where(t => t.Value.Until < now).Select(t => t.Key).ToList())
        {
            tickets.TryRemove(old, out _);
        }
        var id = Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();
        tickets[id] = new Ticket(template, file, installers, by, now.AddMinutes(1));
        return id;
    }

    public Ticket? Take(string id, string by) => tickets.TryRemove(id, out var t) && t.By == by && t.Until >= clock.GetUtcNow() ? t : null;
}

/// <summary>Settings, Company templates (company-templates.js): the list, a template's page, and the export.</summary>
public static class CompanyTemplatesApi
{
    public static void AddCompanyTemplates(this IServiceCollection services)
    {
        services.AddSingleton<CompanyTemplates>();
        services.AddSingleton<InstallerShare>();
        services.AddSingleton<TemplateFiles>();
        services.AddSingleton<TemplateTickets>();
    }

    public static void MapCompanyTemplatesApi(this WebApplication app)
    {
        app.MapGet("/api/templates", (HttpContext context, CompanyTemplates templates, TemplateFiles files) =>
            !Access.Can(context, Permissions.TemplatesManage) ? Access.NotAllowed()
            : Results.Ok(new
            {
                templates = templates.All().Select(t => new { id = t.Id, name = t.Name, about = t.About, picks = t.Picks, by = t.By, changed = t.Changed }),
                things = files.Things().Select(t => new { key = t.Key, kind = t.Kind, name = t.Name, lines = t.Lines, uses = t.Uses, asks = t.Asks, by = t.By, changed = t.Changed }),
                asks = TemplateFiles.Asks.Select(a => new { key = a.Key, label = a.Value }),
            }));

        app.MapPost("/api/templates", (CompanyTemplateForm form, HttpContext context, CompanyTemplates templates, TemplateFiles files, ActivityLog log) =>
        {
            if (Access.RefuseUnless(context, Permissions.TemplatesManage) is { } refused)
            {
                return refused;
            }
            var was = templates.Find(form.Id)?.Name;
            var things = files.Things();
            var (made, problem) = templates.Save(form, things.Select(t => t.Key).ToHashSet(), ActivityLog.Who(context));
            if (made is null)
            {
                return Results.BadRequest(new { error = problem });
            }
            log.Record(context, "admin", "template.save", was is null ? $"Made the company template {made.Name}" : $"Changed the company template {made.Name}", "ok",
                string.Join(", ", things.Where(t => made.Picks.Contains(t.Key)).Select(t => t.Name)));
            return Results.Ok(new { id = made.Id });
        });

        app.MapPost("/api/templates/{id}/copy", (string id, HttpContext context, CompanyTemplates templates, ActivityLog log) =>
        {
            if (Access.RefuseUnless(context, Permissions.TemplatesManage) is { } refused)
            {
                return refused;
            }
            var from = templates.Find(id)?.Name;
            var (made, problem) = templates.Copy(id, ActivityLog.Who(context));
            if (made is null)
            {
                return Results.BadRequest(new { error = problem });
            }
            log.Record(context, "admin", "template.save", $"Made the company template {made.Name}", "ok", $"A copy of {from}");
            return Results.Ok(new { id = made.Id, name = made.Name });
        });

        app.MapPost("/api/templates/{id}/delete", (string id, HttpContext context, CompanyTemplates templates, ActivityLog log) =>
        {
            if (Access.RefuseUnless(context, Permissions.TemplatesManage) is { } refused)
            {
                return refused;
            }
            if (templates.Delete(id) is not { } gone)
            {
                return Results.NotFound(new { error = "That template no longer exists." });
            }
            log.Record(context, "admin", "template.delete", $"Deleted the company template {gone.Name}", "ok", "What was in it stays here.");
            return Results.Ok();
        });

        // The packages in a template with files on a share, looked for on it. The page asks after it has drawn, since a share can be slow.
        app.MapGet("/api/templates/{id}/installers", async (string id, HttpContext context, CompanyTemplates templates, TemplateFiles files, CancellationToken stop) =>
        {
            if (!Access.Can(context, Permissions.TemplatesManage))
            {
                return Access.NotAllowed();
            }
            if (templates.Find(id) is not { } template)
            {
                return Results.NotFound(new { error = "That template no longer exists." });
            }
            var work = Task.Run(() => files.Installers(template), stop);
            return await Task.WhenAny(work, Task.Delay(TimeSpan.FromSeconds(20), stop)) != work
                ? Results.BadRequest(new { error = "The share with the installers did not answer within 20 seconds." })
                : Results.Ok((await work).Select(a => new { id = a.App.Id, name = a.App.Name, size = a.Size, problem = a.Problem }));
        });

        // A file can hold every script and role, so it takes Verify your identity. The answer is a link that works once.
        app.MapPost("/api/templates/{id}/export", (string id, TemplateExportForm form, HttpContext context, CompanyTemplates templates, TemplateTickets tickets, Confirmations confirm) =>
        {
            if ((Access.RefuseUnless(context, Permissions.TemplatesManage) ?? confirm.Refuse(context)) is { } refused)
            {
                return refused;
            }
            if (templates.Find(id) is not { } template)
            {
                return Results.NotFound(new { error = "That template no longer exists." });
            }
            var file = TemplateFiles.FileName(form.File, template.Name);
            return Results.Ok(new { file, link = $"/api/templates/file/{tickets.Give(id, file, form.Installers, ActivityLog.Who(context))}" });
        });

        app.MapGet("/api/templates/file/{ticket}", async (string ticket, HttpContext context, CompanyTemplates templates, TemplateFiles files, TemplateTickets tickets, ActivityLog log, ILogger<TemplateFiles> logger) =>
        {
            if (!Access.Can(context, Permissions.TemplatesManage))
            {
                return Access.NotAllowed();
            }
            if (tickets.Take(ticket, ActivityLog.Who(context)) is not { } t || templates.Find(t.Template) is not { } template)
            {
                return Results.NotFound(new { error = "This link has expired. Export the template again." });
            }
            var contents = files.Make(template, t.Installers);
            var disposition = new ContentDispositionHeaderValue("attachment");
            disposition.SetHttpFileName(t.File);
            context.Response.Headers.ContentDisposition = disposition.ToString();
            context.Response.Headers.CacheControl = "no-store";
            context.Response.ContentType = "application/octet-stream";
            try
            {
                await files.Write(contents, context.Response.Body, context.RequestAborted);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or OperationCanceledException)
            {
                logger.LogWarning(e, "The export of {Template} did not finish", template.Name);
                log.Record(context, "admin", "template.export", $"Could not export the company template {template.Name}", "failed", e is OperationCanceledException ? "The download was cancelled." : e.Message);
                context.Abort(); // the browser then shows a failed download, not a short file
                return Results.Empty;
            }
            log.Record(context, "admin", "template.export", $"Exported the company template {template.Name}", "ok", $"{t.File}, {(contents.Installers.Any(i => i.Entry is not null) ? "with" : "without")} installers");
            return Results.Empty;
        });
    }
}
