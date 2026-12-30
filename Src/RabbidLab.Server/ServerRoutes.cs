namespace RabbidLab.Server;

public static class ServerRoutes
{
    public static void MapRoutes(this WebApplication app, Redirect.Plan? redirect, ConsoleAlso.Plan also)
    {
        // open for everybody, Docker asks it
        app.MapGet("/api/health", () => Results.Ok(new { ok = true }));

        MapConsole(app, redirect, also);
        MapDevices(app);
        MapJobs(app);
        MapDirectory(app);
        MapRest(app);
    }

    private static void MapConsole(WebApplication app, Redirect.Plan? redirect, ConsoleAlso.Plan also)
    {
        app.MapThemesApi();
        app.MapSignIn();
        app.MapCompanySignIn();
        app.MapStatusApi();
        app.MapConsoleAddressApi(redirect, also);
        app.MapConsoleAlsoApi(also);
        app.MapConsoleNamesApi();
        app.MapActivityApi();
        app.MapReportsApi();
        app.MapSessionsApi();
        app.MapRolesApi();
        app.MapRoleMembersApi();
        app.MapLocalAccountsApi();
        app.MapPreviews();
        app.MapMfaApi();
    }

    private static void MapDevices(WebApplication app)
    {
        app.MapClientsApi();
        app.MapCheckInApi();
        app.MapInventoryApi();
        app.MapHelpRequestsApi();
        app.MapGroupsApi();
        app.MapPoliciesApi();
        app.MapProcessesApi();
        app.MapShellApi();
        app.MapEventsApi();
        app.MapServicesApi();
        app.MapFilesApi();
        app.MapRegistryApi();
        app.MapDrivesApi();
        app.MapScreenApi();
        app.MapDevicesApi();
        app.MapConfirmApi();
    }

    private static void MapJobs(WebApplication app)
    {
        app.MapScriptsApi();
        app.MapWorkflowsApi();
        app.MapWmiApi();
        app.MapSoftwareApi();
        app.MapJobsApi();
        app.MapImagingApi();
        app.MapBootApi();
        app.MapImagesApi();
        app.MapInstallsApi();
    }

    private static void MapDirectory(WebApplication app)
    {
        app.MapUsersApi();
        app.MapServiceAccountApi();
        app.MapGivenApi();
        app.MapDirectoryExtrasApi();
        app.MapSyncApi();
        app.MapGroupPolicyApi();
        app.MapNotesApi();
        app.MapFieldsApi();
        app.MapDirectoryActionsApi();
    }

    private static void MapRest(WebApplication app)
    {
        app.MapPrintQueuesApi();
        app.MapEventAlertsApi();
        app.MapWatchingApi();
        app.MapWatchActionsApi();
        app.MapNetBlocksApi();
        app.MapClientSessionsApi();
        app.MapRecoveryApi();
        app.MapDcSettingsApi();
        app.MapNetworkApi();
        app.MapUserKeys();
        app.MapDashboardApi();
        app.MapPictures();
        app.MapPeopleApi();
        app.MapQueueApi();
        app.MapChangesApi();
        app.MapLinksApi();
        app.MapLinkGroupsApi();
        app.MapPortalIconsApi();
        app.MapCloudApi();
        app.MapConnectedAppsApi();
        app.MapBotsApi();
        app.MapCompanyTemplatesApi();
        app.MapSensorsApi();
        app.MapDevToolsApi();
        app.MapBrandApi();
        app.MapAlertsApi();
        app.MapChannelsApi();
        app.MapBannersApi();
        app.MapUpdateApi();
    }
}
