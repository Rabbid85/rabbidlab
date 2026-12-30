using RabbidLab.Shared;

namespace RabbidLab.Server;

/// <summary>Columns null puts the usual ones back. Same does every device of that kind</summary>
public sealed record DeviceForm(string? Name, string? Group, List<List<string>?>? Columns, bool Same);

public sealed partial class Sensors
{
    // four on the page, the fifth is what they took off
    private const int Columns = 5;
    private const int MostInColumn = 12;

    private SensorDevices Devices() =>
        new(file.Read().Sensors, sensor => StateOf(sensor).Reading);

    /// <summary>name, group and what the device shows. Null when it worked</summary>
    public string? ChangeDevice(string id, DeviceForm form)
    {
        lock (gate)
        {
            if (Find(id) is not { } sensor)
            {
                return Gone;
            }
            if (Words.Blank(form.Name) is not { } name || name.Length > SensorForms.MostName)
            {
                return $"Enter a name of up to {SensorForms.MostName} characters.";
            }

            var saved = file.Read();
            var groups = Known(saved);
            var (group, problem) = Grouping.Join(groups, form.Group);
            if (problem is not null)
            {
                return problem;
            }

            var devices = Devices();
            var head = devices.HeadOf(sensor);
            head.Name = name;
            if (!Grouping.Same.Equals(head.Group, group))
            {
                MoveDevice(head, group, devices);
            }
            saved.Groups = groups;

            var columns = CleanColumns(form.Columns);
            var kind = KindOf(head, devices);
            foreach (var other in saved.Sensors.Where(other => other == head || form.Same && IsHeadOf(other, kind, devices)))
            {
                other.Shows = columns;
            }
            file.Save(saved);
            return null;
        }
    }

    /// <summary>puts a sensor in another one's device, or on its own again. Null when it worked</summary>
    public string? PutInDevice(string id, string? device)
    {
        lock (gate)
        {
            if (Find(id) is not { } sensor || Find(device ?? id) is not { } other)
            {
                return Gone;
            }

            var devices = Devices();
            var head = devices.HeadOf(sensor);

            // the one that carries the device leaves, so the rest needs another to hold on to
            if (device is null && head == sensor)
            {
                return "This check names the device. Take the other checks out instead.";
            }
            sensor.PartOf = device is null ? id : devices.HeadOf(other).Id;
            file.Save(file.Read());
            return null;
        }
    }

    // its other checks go along, or Rows shows them in the old group
    private void MoveDevice(Sensor head, string? group, SensorDevices devices)
    {
        foreach (var sensor in file.Read().Sensors.Where(sensor => devices.HeadOf(sensor) == head))
        {
            sensor.Group = group;
        }
    }

    private bool IsHeadOf(Sensor sensor, string kind, SensorDevices devices) =>
        devices.HeadOf(sensor) == sensor && KindOf(sensor, devices) == kind;

    // a page with a TrueNAS behind it is a TrueNAS
    private string KindOf(Sensor head, SensorDevices devices)
    {
        if (devices.LentTo(head) is not null)
        {
            return "vmware";
        }
        var kinds = file.Read().Sensors
            .Where(sensor => devices.HeadOf(sensor) == head)
            .Select(sensor => sensor.Kind)
            .ToList();
        return kinds.Find(SensorKinds.ReadsDevice) ?? kinds.Find(kind => kind == "hw") ?? head.Kind;
    }

    private static List<List<string>>? CleanColumns(List<List<string>?>? columns)
    {
        if (columns is null)
        {
            return null;
        }
        return
        [
            .. columns.Take(Columns).Select(column => (column ?? [])
                .Where(part => part is { Length: > 0 and <= 40 })
                .Distinct()
                .Take(MostInColumn)
                .ToList()),
        ];
    }
}
