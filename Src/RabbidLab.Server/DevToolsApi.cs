namespace RabbidLab.Server;

public sealed record DevToolsForm(bool? On = null, bool? SkipMfa = null);

public static class DevToolsApi
{
    public static void MapDevToolsApi(this WebApplication app)
    {
        // a release doesn't have any of this
        if (Product.Dev)
        {
            app.MapGet("/api/devtools", View);
            app.MapPost("/api/devtools", Change);
        }
    }

    private static IResult View(SettingsStore settings) =>
        Results.Ok(new { on = settings.Current.DevTools, skipMfa = settings.Current.DevSkipMfa });

    private static IResult Change(
        DevToolsForm form,
        HttpContext context,
        SettingsStore settings,
        Confirmations confirmations,
        ActivityLog log)
    {
        if (Access.RefuseUnless(context, Permissions.UpdatesAuto) is { } refused)
        {
            return refused;
        }

        if (form.SkipMfa is { } skip)
        {
            var isTurnedOn = skip && !settings.Current.DevSkipMfa;
            if (isTurnedOn && confirmations.Refuse(context) is { } unconfirmed)
            {
                return unconfirmed;
            }
            settings.Change(changed => changed.DevSkipMfa = skip);
            var title = skip ? "Allowed sign-ins to skip MFA (Rabbid Lab Dev)" : "Required MFA again for every sign-in";
            log.Record(context, "access", "devtools.skipmfa", title);
        }

        if (form.On is { } on)
        {
            settings.Change(changed => changed.DevTools = on);
            log.Record(context, "admin", "devtools", on ? "Enabled Developer tools" : "Disabled Developer tools");
        }
        return View(settings);
    }
}
