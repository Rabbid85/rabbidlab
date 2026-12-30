namespace RabbidLab.Server;

public static partial class InstallsApi
{
    /// <summary>the new Windows' client is here. Whoever approved the install approved it too, null when Devices is full</summary>
    public static (Client Client, string Secret)? Joined(HttpContext context, Install install, JoinForm form)
    {
        var services = context.RequestServices;
        var address = ActivityLog.Address(context);
        var joining = new JoiningComputer(install.Computer, form.Os, form.Version, address);
        if (services.GetRequiredService<Clients>().JoinInstalled(install.Client, joining, install.By) is not var (client, secret))
        {
            return null;
        }

        // null means its first join got here and only our answer got lost
        if (services.GetRequiredService<Installs>().Joined(install.Id, client.Id) is not null)
        {
            RecordInstalled(services, install, client, address);
            GoOn(services, install, client);
        }

        return (client, secret);
    }

    private static void RecordInstalled(IServiceProvider services, Install install, Client client, string? address)
    {
        services.GetRequiredService<ActivityLog>().Record(
            $"The client on {client.Computer}",
            address,
            "clients",
            "imaging.installed",
            $"Windows was installed on {client.Computer} with {install.SetupName}",
            "ok",
            target: client.Computer);
        services.GetRequiredService<DeviceActivity>().Note(
            client.Id,
            DeviceActivity.Link,
            "Windows installed",
            $"From the setup {install.SetupName}. Everything that was on the disk was erased.",
            install.By);
    }

    // a reimaged computer gets the setup's steps from its job, a new one gets them here
    private static void GoOn(IServiceProvider services, Install install, Client client)
    {
        var runner = services.GetRequiredService<JobRunner>();
        if (!install.New)
        {
            runner.Poke();
            return;
        }

        var setups = services.GetRequiredService<SetupStore>();
        if (setups.Find(install.Setup) is { } setup && setups.Steps(setup) is { Count: > 0 } steps)
        {
            var wanted = new StepsToRun(Imaging.RunPrefix + setup.Id, $"Set up {client.Computer} with {setup.Name}", steps);
            var run = runner.RunSteps(wanted, [client.Id], install.By);
            services.GetRequiredService<Installs>().SetRun(install.Id, run.Id);
        }

        // a workflow that reimages whatever gets approved would start this one over
        var workflows = services.GetRequiredService<Workflows>();
        workflows.Happened(Workflows.Approved, client, workflow => !workflows.Reimages(workflow.Steps));
    }
}
