namespace RabbidLab.Server;

/// <summary>everything the Alerts page shows, in one answer</summary>
public sealed class EventAlertsView(
    EventAlerts events,
    Alerts alerts,
    Channels channels,
    PersonJobs workflows,
    SignInLearning learning,
    AuditCollector audit,
    TimeProvider clock)
{
    public object All()
    {
        var start = alerts.StartType();
        return new
        {
            events = AlertEvents.All.Select(View),
            rules = events.Rules(),
            fired = events.Fired(),
            types = alerts.Types().Select(View),
            channels = channels.Brief(),
            start = start.Id,

            // a new alert starts with the same notifications
            startTo = start.To,
            quiet = alerts.Quiet(clock.GetUtcNow().UtcDateTime),
            workflows = workflows.ForAlerts().Select(workflow => new { workflow.Id, workflow.Name }),
            privileged = AlertEvents.Privileged,
            programs = events.Programs(),
            learning = learning.View(),
            dcs = audit.Dcs().Select(dc => new
            {
                name = dc.Name,
                state = dc.State.State,
                problem = dc.State.Problem,
                read = dc.State.LastRead,
                last = dc.State.LastAt,
            }),
        };
    }

    private static object View(AlertEvent alert) => new
    {
        alert.Id,
        alert.Area,
        alert.Name,
        alert.Fixed,
        alert.Fields,
        alert.Severity,
        alert.User,
        alert.NotYet,
        alert.Note,
        alert.Times,
        alert.Minutes,
        alert.Per,
        alert.Distinct,
    };

    private object View(AlertType type) => new
    {
        type.Id,
        type.Name,
        type.After,
        type.Again,
        type.Back,
        type.To,
        sendTo = channels.NamesOf(type.To),
    };
}
