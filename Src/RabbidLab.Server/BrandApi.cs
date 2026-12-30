namespace RabbidLab.Server;

public static class BrandApi
{
    public static void MapBrandApi(this WebApplication app)
    {
        app.MapGet("/api/brand", (SettingsStore settings) => Results.Ok(Brand.Read(settings.Current)));
        app.MapPost("/api/brand", Change);
    }

    private static IResult Change(BrandForm form, HttpContext context, SettingsStore settings, ActivityLog log)
    {
        if (Access.RefuseUnless(context, Permissions.AppearanceBrand) is { } refused)
        {
            return refused;
        }

        if (Brand.Problem(form) is { } problem)
        {
            return Results.BadRequest(new { error = problem });
        }

        settings.Change(s => Brand.Apply(s, form));
        if (form.ClientName is not null)
        {
            InstallEntry.Keep(settings.Current.ClientName);
        }

        log.Record(context, "admin", "brand", $"Changed the lab's {string.Join(" and ", ChangedParts(form))}");
        return Results.Ok(Brand.Read(settings.Current));
    }

    private static IEnumerable<string> ChangedParts(BrandForm form)
    {
        (object? Value, string Name)[] parts =
        [
            (form.Name, "name"),
            (form.Icon, "icon"),
            (form.Accent, "accent colour"),
            (form.Tagline, "tagline"),
            (form.Background, "sign-in background"),
            (form.Card, "sign-in card"),
            (form.Size, "sign-in card size"),
            (form.Quote, "sign-in quote"),
            (form.QuoteKind, "kind of quote"),
            (form.Quotes, "own quotes"),
            (form.Look, "default look"),
            (form.ClientName, "name on people's computers"),
        ];
        return parts.Where(p => p.Value is not null).Select(p => p.Name);
    }
}
