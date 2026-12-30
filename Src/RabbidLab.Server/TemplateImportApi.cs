using Microsoft.AspNetCore.Http.Features;

namespace RabbidLab.Server;

/// <summary>importing a file. it can hold scripts, roles and all kinds of settings, so only administrators do that</summary>
public static class TemplateImportApi
{
    private const long Gigabyte = 1024L * 1024 * 1024;

    public static void MapTemplateImportApi(this WebApplication app)
    {
        app.MapPost("/api/templates/import", Upload);
        app.MapGet("/api/templates/import/{id}", View);
        app.MapGet("/api/templates/import/{id}/item", ViewItem);
        app.MapPost("/api/templates/import/{id}/run", Run);
        app.MapPost("/api/templates/import/{id}/close", Close);
    }

    public static bool MayImport(HttpContext context) =>
        Access.Can(context, Permissions.TemplatesManage)
        && context.RequestServices.GetRequiredService<Roles>().IsAdmin(Who.Of(context.User));

    // the file is the body. nothing in it is used yet, the page only shows what's in it
    private static async Task<IResult> Upload(HttpContext context, TemplateImports imports)
    {
        if (RefuseChange(context) is { } refused)
        {
            return refused;
        }

        var length = context.Request.ContentLength ?? 0;
        if (length is <= 0 or > TemplateImports.MostUpload)
        {
            return Results.BadRequest(new { error = $"Files of up to {TemplateImports.MostUpload / Gigabyte} GB can be imported." });
        }

        if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
        {
            limit.MaxRequestBodySize = TemplateImports.MostUpload;
        }

        try
        {
            var (import, problem) = await imports.Add(context.Request.Body, length, ActivityLog.Who(context), context.RequestAborted);
            return import is null ? Results.BadRequest(new { error = problem }) : Results.Ok(new { id = import.Id });
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
        {
            return Results.BadRequest(new { error = $"The file could not be saved on the server. {problem.Message}" });
        }
    }

    private static IResult View(string id, HttpContext context, TemplateImports imports, TemplateImportView view)
    {
        if (Refuse(context) is { } refused)
        {
            return refused;
        }

        return imports.Find(id, ActivityLog.Who(context)) is { } import ? Results.Ok(view.Of(import)) : Closed();
    }

    private static IResult ViewItem(string id, string key, HttpContext context, TemplateImports imports, TemplateImportView view)
    {
        if (Refuse(context) is { } refused)
        {
            return refused;
        }

        var import = imports.Find(id, ActivityLog.Who(context));
        return import is not null && view.Item(import, key) is { } item ? Results.Ok(item) : Closed();
    }

    // scripts in the file run as SYSTEM and its roles give access, so ask who it is first
    private static IResult Run(
        string id,
        TemplateImportForm form,
        HttpContext context,
        TemplateImports imports,
        TemplateImporter importer,
        Confirmations confirmations)
    {
        if ((RefuseChange(context) ?? confirmations.Refuse(context)) is { } refused)
        {
            return refused;
        }

        if (imports.Find(id, ActivityLog.Who(context)) is not { } import)
        {
            return Closed();
        }

        var problem = importer.Start(import, form, Who.Of(context.User), ActivityLog.Address(context));
        return problem is null ? Results.Ok() : Results.BadRequest(new { error = problem });
    }

    private static IResult Close(string id, HttpContext context, TemplateImports imports)
    {
        if (RefuseChange(context) is { } refused)
        {
            return refused;
        }

        if (imports.Find(id, ActivityLog.Who(context)) is { } import)
        {
            imports.Close(import);
        }

        return Results.Ok();
    }

    private static IResult? RefuseChange(HttpContext context) =>
        Access.RefuseUnless(context, Permissions.TemplatesManage) ?? Refuse(context);

    private static IResult? Refuse(HttpContext context) =>
        MayImport(context) ? null : Access.Forbidden("Only administrators can import a file.");

    private static IResult Closed() => Results.NotFound(new { error = "The file is no longer open. Choose it again.", closed = true });
}
