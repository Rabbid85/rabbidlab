using System.Globalization;
using System.Text.RegularExpressions;

namespace RabbidLab.Server;

/// <summary>what a check found. Title and Detail are only shown by Check now</summary>
public sealed record Probe(
    bool Ok,
    int? Ms = null,
    string? Note = null,
    bool Warn = false,
    string? Detail = null,
    string? Title = null,
    List<ProbePart>? Parts = null,
    string? Pin = null,
    DeviceReading? Reading = null)
{
    public static Probe Down(string note) => new(false, Note: note);

    /// <summary>for a device with parts, the worst one it watches decides</summary>
    public static Probe OfParts(Sensor sensor, List<ProbePart> parts, int ms)
    {
        var watched = parts.Where(part => part.IsWatched(sensor)).ToList();
        var worst = watched.Find(part => part.State == "bad") ?? watched.Find(part => part.State == "warn");
        return new Probe(worst?.State != "bad", ms)
        {
            Note = worst is null ? "All OK" : $"{worst.Name}: {worst.Now}",
            Warn = worst?.State == "warn",
            Parts = parts,
        };
    }
}

/// <summary>one part of a device, such as its fans. State is ok, warn or bad</summary>
public sealed partial record ProbePart(string Key, string Name, string Now, string State)
{
    public bool IsWatched(Sensor sensor) => sensor.Watch is null || sensor.Watch.Contains(Key);

    /// <summary>the number for its chart, null when it's only words</summary>
    public static double? Number(string key, string? now)
    {
        var pattern = key switch
        {
            "temps" => Degrees(),
            "space" => FreePercent(),
            "battery" => Percent(),
            _ => null,
        };
        var numbers = pattern?.Matches(now ?? "")
            .Select(match => double.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture))
            .ToList();
        if (numbers is not { Count: > 0 })
        {
            return null;
        }
        return key == "space" ? numbers.Min() : numbers.Max();
    }

    /// <summary>the fullest one, null when none of them say their size</summary>
    public static ProbePart? Space(IEnumerable<(string Name, double? Size, double? Free)> spaces, int limit)
    {
        var known = spaces
            .Where(space => space.Size > 0 && space.Free is not null)
            .Select(space => (space.Name, Percent: 100 * space.Free!.Value / space.Size!.Value))
            .ToList();
        if (known.Count == 0)
        {
            return null;
        }

        var fullest = known.MinBy(space => space.Percent);
        return new ProbePart(
            "space",
            "Free space",
            $"Warn below {limit} % · {fullest.Name} has {fullest.Percent:0} % free",
            fullest.Percent < limit ? "warn" : "ok");
    }

    [GeneratedRegex(@"(-?\d+(?:\.\d+)?) °C")]
    private static partial Regex Degrees();

    [GeneratedRegex(@"(\d+(?:\.\d+)?) % free")]
    private static partial Regex FreePercent();

    [GeneratedRegex(@"(\d+(?:\.\d+)?) %")]
    private static partial Regex Percent();
}

public interface ISensorProbe
{
    Task<Probe> Check(Sensor sensor, CancellationToken stop);
}
