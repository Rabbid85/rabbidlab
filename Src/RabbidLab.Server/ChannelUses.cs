namespace RabbidLab.Server;

public sealed record ChannelUse(int Sensors, int Links, int Types, int Alerts, List<string> Names);

/// <summary>who sends to a channel, so nobody deletes one that's in use without knowing</summary>
public sealed class ChannelUses(Sensors sensors, Alerts alerts, EventAlerts events)
{
    public ChannelUse Of(string channel)
    {
        var (sensorCount, links, sensorNames) = sensors.Using(channel);
        var types = alerts.Types().Where(type => type.To.Contains(channel)).Select(type => type.Name).ToList();
        var rules = events.Rules().Where(rule => rule.To.Contains(channel)).Select(EventAlerts.NameOf).ToList();

        return new ChannelUse(sensorCount, links, types.Count, rules.Count, [.. types, .. rules, .. sensorNames]);
    }
}
