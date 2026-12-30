namespace RabbidLab.Server;

public static class DcSettingsApi
{
    private const StringSplitOptions Tidy = StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries;

    public static void AddDcSettings(this IServiceCollection services)
    {
        services.AddSingleton<IDcProbe, NetworkDcProbe>();
        services.AddSingleton<IHardeningComputers, ClientHardeningComputers>();
        services.AddSingleton<DcSettings>();
    }

    public static void MapDcSettingsApi(this WebApplication app)
    {
        app.MapGet("/api/ad/dcs", View);
    }

    // again reads the DCs now, dc names the ones to read
    private static Task<IResult> View(bool? again, string? dc, HttpContext context, DcSettings settings) => UsersApi.Try(
        context,
        Permissions.AdView,
        async () => Results.Ok(await settings.View(again == true, dc?.Split(',', Tidy), context.RequestAborted)),
        change: false,
        whole: true);
}
