using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed class FakeProbe : ISensorProbe
{
    public Dictionary<string, Probe> Finds { get; } = [];

    public Dictionary<string, TaskCompletionSource<Probe>> Hanging { get; } = [];

    public Task<Probe> Check(Sensor sensor, CancellationToken stop) => Hanging.TryGetValue(sensor.Target, out var hanging)
        ? hanging.Task
        : Task.FromResult(Finds.GetValueOrDefault(sensor.Target) ?? new Probe(true, 5));
}
