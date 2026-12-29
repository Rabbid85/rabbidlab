namespace RabbidLab.Server;

public sealed partial class Sensors
{
    /// <summary>how a watched link is doing, null when it's paused, gone or not checked yet</summary>
    public LinkState? AsLink(string id)
    {
        lock (gate)
        {
            if (Find(id) is not { Paused: false } sensor)
            {
                return null;
            }

            var state = StateOf(sensor);
            if (state.Status == "new")
            {
                return null;
            }

            var isDown = state.Status == "down";
            return new LinkState(!isDown, isDown, state.Ms, null, isDown ? state.Since : null, state.Checked)
            {
                Why = isDown && state.Note is not null ? PlainText.LowerFirst(state.Note) : null,
                Week = state.Uptime(168),
            };
        }
    }

    /// <summary>its alert type by name, empty when it doesn't alert, null when it's gone</summary>
    public string? AlertOf(string id)
    {
        lock (gate)
        {
            if (Find(id) is not { } sensor)
            {
                return null;
            }
            return sensor.Paused ? "" : alerts.Type(sensor.Rule)?.Name ?? "";
        }
    }

    /// <summary>why a link can't be watched, or null</summary>
    public string? CanWatch(string? sensor, string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var address) || address.Scheme is not ("http" or "https"))
        {
            return "Only http:// and https:// addresses can have alerts.";
        }

        lock (gate)
        {
            return Find(sensor) is not null || file.Read().Sensors.Count < Most
                ? null
                : $"{Product.Title} supports up to {Most} sensors.";
        }
    }

    /// <summary>makes or updates the sensor behind a watched link. No alert type keeps the one it has</summary>
    public (string? Id, string? Problem) Watch(string? sensor, Link link, string? type, string by)
    {
        lock (gate)
        {
            var old = Find(sensor) is { Kind: "web" } found ? found : null;
            var form = old is null ? new SensorForm { Kind = "web", Every = 60 } : SensorForm.Of(old);
            var (made, problem) = Save(old?.Id, form with
            {
                Name = link.Name,
                Target = link.Url,
                Group = link.Group,
                Rule = type,
            }, by);
            if (made is null)
            {
                return (null, problem);
            }

            if (!made.Link)
            {
                made.Link = true;
                file.Save(file.Read());
            }
            return (made.Id, null);
        }
    }
}
