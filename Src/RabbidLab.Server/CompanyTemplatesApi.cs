using Microsoft.Net.Http.Headers;

namespace RabbidLab.Server;

public sealed record TemplateExportForm(string? File, bool Installers = true);

/// <summary>the Company templates page under Settings, and the file it exports</summary>
public static class CompanyTemplatesApi
{
    private const string Area = "admin";
    private static readonly TimeSpan LongestLook = TimeSpan.FromSeconds(20);

    public static void AddCompanyTemplates(this IServiceCollection services)
    {
        services.AddSingleton<CompanyTemplates>();
        services.AddSingleton<InstallerShare>();
        services.AddSingleton<TemplateFiles>();
        services.AddSingleton<TemplateTickets>();
        services.AddSingleton<TemplateImports>();
        services.AddSingleton<TemplateAnswers>();
        services.AddSingleton<TemplateSaver>();
        services.AddSingleton<TemplateImporter>();
        services.AddSingleton<TemplateImportView>();
    }

    public static void MapCompanyTemplatesApi(this WebApplication app)
    {
        app.MapGet("/api/templates", View);
        app.MapPost("/api/templates", Save);
        app.MapPost("/api/templates/{id}/copy", Copy);
        app.MapPost("/api/templates/{id}/delete", Delete);
        app.MapGet("/api/templates/{id}/installers", LookAtInstallers);
        app.MapPost("/api/templates/{id}/export", Export);
        app.MapGet("/api/templates/file/{ticket}", Download);
        app.MapTemplateImportApi();
    }

    private static IResult View(HttpContext context, CompanyTemplates templates, TemplateFiles files)
    {
        if (!Access.Can(context, Permissions.TemplatesManage))
        {
            return Access.NotAllowed();
        }

        return Results.Ok(new
        {
            templates = templates.All().Select(template => new
            {
                id = template.Id,
                name = template.Name,
                about = template.About,
                picks = template.Picks,
                by = template.By,
                changed = template.Changed,
            }),
            things = files.Things().Select(thing => new
            {
                key = thing.Key,
                kind = thing.Kind,
                name = thing.Name,
                lines = thing.Lines,
                uses = thing.Uses,
                asks = thing.Asks,
                by = thing.By,
                changed = thing.Changed,
            }),
            asks = TemplateQuestions.Labels.Select(question => new { key = question.Key, label = question.Value }),
            canImport = TemplateImportApi.MayImport(context),
        });
    }

    private static IResult Save(CompanyTemplateForm form, HttpContext context, CompanyTemplates templates, TemplateFiles files, ActivityLog log)
    {
        if (Access.RefuseUnless(context, Permissions.TemplatesManage) is { } refused)
        {
            return refused;
        }

        var isNew = templates.Find(form.Id) is null;
        var things = files.Things();
        var (saved, problem) = templates.Save(form, things.Select(thing => thing.Key).ToHashSet(), ActivityLog.Who(context));
        if (saved is null)
        {
            return Results.BadRequest(new { error = problem });
        }

        var names = things.Where(thing => saved.Picks.Contains(thing.Key)).Select(thing => thing.Name);
        var title = $"{(isNew ? "Made" : "Changed")} the company template {saved.Name}";
        log.Record(context, Area, "template.save", title, detail: string.Join(", ", names), target: saved.Name);
        return Results.Ok(new { id = saved.Id });
    }

    private static IResult Copy(string id, HttpContext context, CompanyTemplates templates, ActivityLog log)
    {
        if (Access.RefuseUnless(context, Permissions.TemplatesManage) is { } refused)
        {
            return refused;
        }

        var original = templates.Find(id)?.Name;
        var (copy, problem) = templates.Copy(id, ActivityLog.Who(context));
        if (copy is null)
        {
            return Results.BadRequest(new { error = problem });
        }

        log.Record(
            context,
            Area,
            "template.save",
            $"Made the company template {copy.Name}",
            detail: $"A copy of {original}",
            target: copy.Name);
        return Results.Ok(new { id = copy.Id, name = copy.Name });
    }

    private static IResult Delete(string id, HttpContext context, CompanyTemplates templates, ActivityLog log)
    {
        if (Access.RefuseUnless(context, Permissions.TemplatesManage) is { } refused)
        {
            return refused;
        }

        if (templates.Delete(id) is not { } gone)
        {
            return NotFound(CompanyTemplates.Gone);
        }

        log.Record(
            context,
            Area,
            "template.delete",
            $"Deleted the company template {gone.Name}",
            detail: "What was in it stays here.",
            target: gone.Name);
        return Results.Ok();
    }

    // the page asks for this once it's drawn, a share can be slow
    private static async Task<IResult> LookAtInstallers(
        string id,
        HttpContext context,
        CompanyTemplates templates,
        TemplateFiles files,
        CancellationToken stop)
    {
        if (!Access.Can(context, Permissions.TemplatesManage))
        {
            return Access.NotAllowed();
        }

        if (templates.Find(id) is not { } template)
        {
            return NotFound(CompanyTemplates.Gone);
        }

        try
        {
            var found = await Task.Run(() => files.Installers(template), stop).WaitAsync(LongestLook, stop);
            return Results.Ok(found.Select(package => new
            {
                id = package.App.Id,
                name = package.App.Name,
                size = package.Size,
                problem = package.Problem,
            }));
        }
        catch (TimeoutException)
        {
            return Results.BadRequest(new { error = "The share with the installers did not answer within 20 seconds." });
        }
    }

    // a file can hold every script and role, so ask who it is first. the answer is a link that works once
    private static IResult Export(
        string id,
        TemplateExportForm form,
        HttpContext context,
        CompanyTemplates templates,
        TemplateTickets tickets,
        Confirmations confirmations)
    {
        if ((Access.RefuseUnless(context, Permissions.TemplatesManage) ?? confirmations.Refuse(context)) is { } refused)
        {
            return refused;
        }

        if (templates.Find(id) is not { } template)
        {
            return NotFound(CompanyTemplates.Gone);
        }

        var file = TemplateFiles.FileName(form.File, template.Name);
        var ticket = tickets.Give(id, file, form.Installers, ActivityLog.Who(context));
        return Results.Ok(new { file, link = $"/api/templates/file/{ticket}" });
    }

    private static async Task<IResult> Download(
        string ticket,
        HttpContext context,
        CompanyTemplates templates,
        TemplateFiles files,
        TemplateTickets tickets,
        ActivityLog log,
        ILogger<TemplateFiles> logger)
    {
        if (!Access.Can(context, Permissions.TemplatesManage))
        {
            return Access.NotAllowed();
        }

        if (tickets.Take(ticket, ActivityLog.Who(context)) is not { } given || templates.Find(given.Template) is not { } template)
        {
            return NotFound("This link has expired. Export the template again.");
        }

        var contents = files.ContentsOf(template, given.Installers);
        var disposition = new ContentDispositionHeaderValue("attachment");
        disposition.SetHttpFileName(given.File);
        context.Response.Headers.ContentDisposition = disposition.ToString();
        context.Response.Headers.CacheControl = "no-store";
        context.Response.ContentType = "application/octet-stream";
        try
        {
            await files.Write(contents, context.Response.Body, context.RequestAborted);
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            logger.LogWarning(problem, "The export of {Template} did not finish", template.Name);
            var why = problem is OperationCanceledException ? "The download was cancelled." : problem.Message;
            log.Record(
                context,
                Area,
                "template.export",
                $"Could not export the company template {template.Name}",
                "failed",
                why,
                target: template.Name);

            // so the browser says it failed instead of keeping half a file
            context.Abort();
            return Results.Empty;
        }

        var hasInstallers = contents.Installers.Exists(installer => installer.Entry is not null);
        var detail = $"{given.File}, {(hasInstallers ? "with" : "without")} installers";
        log.Record(
            context,
            Area,
            "template.export",
            $"Exported the company template {template.Name}",
            detail: detail,
            target: template.Name);
        return Results.Empty;
    }

    private static IResult NotFound(string error) => Results.NotFound(new { error });
}
