namespace RabbidLab.Server;

/// <summary>what has to happen once before the first request</summary>
public static class ServerStart
{
    /// <summary>--add-admin and the others run and exit, null when there was none in the arguments</summary>
    public static int? RunCommand(this WebApplication app, string[] args) =>
        app.AddAdminCommand(args)
        ?? app.ResetMfaCommand(args)
        ?? app.UnlockCommand(args)
        ?? app.AddBotCommand(args)
        ?? SetupCode.Command(app, args);

    /// <summary>data saved by an older version is brought up to date, each of these does nothing the second time</summary>
    public static void ConvertOldData(this IServiceProvider services)
    {
        var sensors = services.GetRequiredService<Sensors>();
        services.GetRequiredService<Alerts>().Seed(sensors.StartAlerts(), services.GetRequiredService<Channels>().Defaults());
        var linkSensors = services.GetRequiredService<Links>().All().Select(l => l.Sensor).OfType<string>();
        sensors.Settle(linkSensors);

        DeviceGroups.FromTiers(services);
        services.GetRequiredService<Jobs>().GroupToGroups();
        WorkflowJobs.Convert(services);
        PeopleStart.Make(services);
        DevicePolicies.FromSettings(services);
    }
}
