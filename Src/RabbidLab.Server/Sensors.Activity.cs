namespace RabbidLab.Server;

/// <summary>a sensor went down, came back or has a warning, What is down, up or warn</summary>
public sealed record SensorChange(string Id, string Sensor, DateTime At, string What, string Text);

// what the Activity page shows of the sensors. What people do with them is in the activity log
public sealed partial class Sensors
{
    /// <summary>the last hundred of each sensor, in no order</summary>
    public IReadOnlyList<SensorChange> StatusChanges(DateTime since)
    {
        lock (gate)
        {
            return
            [
                .. file.Read().Sensors.SelectMany(sensor => StateOf(sensor).Events
                    .Where(entry => entry.At >= since && IsStatus(entry))
                    .Select(entry => new SensorChange(sensor.Id, sensor.Name, entry.At, entry.What, entry.Text))),
            ];
        }
    }

    /// <summary>when a sensor last changed</summary>
    public DateTime LastStatusChange()
    {
        lock (gate)
        {
            return file.Read().Sensors
                .Select(sensor => StateOf(sensor).Events.FindLast(IsStatus)?.At ?? default)
                .DefaultIfEmpty()
                .Max();
        }
    }

    private static bool IsStatus(SensorEvent entry) => entry.What is "down" or "up" or "warn";
}
