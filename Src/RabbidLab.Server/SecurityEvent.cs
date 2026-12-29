using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace RabbidLab.Server;

/// <summary>one entry from a domain controller's Security log</summary>
public sealed record SecurityEvent(
    int Id,
    long Record,
    DateTime At,
    string Dc,
    IReadOnlyDictionary<string, string> Data)
{
    /// <summary>everything one LDAP request did shares this</summary>
    public string Operation => Get("OpCorrelationID") ?? $"r{Record}";

    /// <summary>null for a dash too, that's how Windows writes nothing</summary>
    public string? Get(string name) =>
        Data.TryGetValue(name, out var value) && value.Length > 0 && value != "-" ? value : null;

    /// <summary>null when the XML isn't an event</summary>
    public static SecurityEvent? Parse(string xml, string dc)
    {
        try
        {
            return Read(XElement.Parse(xml), dc);
        }
        catch (XmlException)
        {
            return null;
        }
    }

    private static SecurityEvent? Read(XElement root, string dc)
    {
        const DateTimeStyles Utc = DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal;
        var space = root.Name.Namespace;
        var system = root.Element(space + "System");
        var time = system?.Element(space + "TimeCreated")?.Attribute("SystemTime")?.Value;
        if (!int.TryParse(system?.Element(space + "EventID")?.Value, out var id)
            || !long.TryParse(system?.Element(space + "EventRecordID")?.Value, out var record)
            || !DateTime.TryParse(time, CultureInfo.InvariantCulture, Utc, out var at))
        {
            return null;
        }

        var data = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var field in root.Element(space + "EventData")?.Elements(space + "Data") ?? [])
        {
            if (field.Attribute("Name")?.Value is { Length: > 0 } name)
            {
                data[name] = field.Value;
            }
        }

        return new SecurityEvent(id, record, at, dc, data);
    }
}
