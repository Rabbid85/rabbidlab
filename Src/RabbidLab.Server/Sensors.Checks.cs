namespace RabbidLab.Server;

public sealed partial class Sensors
{
    private const int ChecksAtOnce = 32;
    private static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan SaveAfterChange = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan SaveSamples = TimeSpan.FromMinutes(5);

    private readonly HashSet<string> busy = [];
    private readonly HashSet<string> checkSoon = [];
    private readonly SemaphoreSlim slots = new(ChecksAtOnce);
    private bool isChanged;
    private bool hasSamples;
    private DateTime savedAt;

    /// <summary>Check now in the window, nothing is kept</summary>
    public async Task<(Probe? Probe, string? Problem)> Try(SensorForm form, bool testing, CancellationToken stop)
    {
        var (sensor, problem) = SensorForms.Read(form);
        if (sensor is null)
        {
            return (null, problem);
        }
        if (CheckLogin(sensor, form) is { } refused)
        {
            return (null, refused);
        }

        if (UsesTypedLogin(sensor, form))
        {
            sensor.Typed = Login.From(form.NewLogin!, TypedKind(sensor, form.NewLogin!));
        }
        if (testing && DevTools.IsTest(sensor.Target))
        {
            sensor.Expires = Now + DevTools.Lasts;
        }
        sensor.Trying = true;
        return (Flip(sensor, await probe.Check(sensor, stop)), null);
    }

    /// <summary>false when it's gone</summary>
    public async Task<bool> CheckNow(string id, CancellationToken stop)
    {
        Sensor? sensor;
        lock (gate)
        {
            sensor = Find(id);
            if (sensor is null || !busy.Add(id))
            {
                return sensor is not null;
            }
        }
        await Check(sensor, stop);
        await SendAlerts(stop);
        return true;
    }

    /// <summary>checks what's due and sends the alerts, every few seconds</summary>
    public async Task Tick(CancellationToken stop)
    {
        var checks = Task.WhenAll(TakeDue().Select(sensor => CheckInTurn(sensor, stop)));

        // a dead NAS takes 45 seconds to give up on, the rest don't wait for it
        await Task.WhenAny(checks, Task.Delay(LongestWait, stop));
        stop.ThrowIfCancellationRequested();
        await SendAlerts(stop);
        lock (gate)
        {
            var isDue = isChanged && Now - savedAt >= SaveAfterChange || hasSamples && Now - savedAt >= SaveSamples;
            if (isDue)
            {
                Flush();
            }
        }
    }

    private List<Sensor> TakeDue()
    {
        lock (gate)
        {
            DropExpired();
            ResumeOverdue();
            var due = file.Read().Sensors.Where(IsDue).ToList();
            foreach (var sensor in due)
            {
                busy.Add(sensor.Id);
                checkSoon.Remove(sensor.Id);
            }
            return due;
        }
    }

    private void ResumeOverdue()
    {
        var saved = file.Read();
        var over = saved.Sensors.Where(sensor => sensor.Paused && sensor.PausedUntil <= Now).ToList();
        foreach (var sensor in over)
        {
            ResumeOne(sensor, "Resumed when the pause ended");
        }
        if (over.Count > 0)
        {
            file.Save(saved);
        }
    }

    private bool IsDue(Sensor sensor)
    {
        if (sensor.Paused || busy.Contains(sensor.Id))
        {
            return false;
        }
        if (checkSoon.Contains(sensor.Id) || StateOf(sensor).Checked is not { } last)
        {
            return true;
        }
        return (Now - last).TotalSeconds >= sensor.Every - 1;
    }

    private async Task CheckInTurn(Sensor sensor, CancellationToken stop)
    {
        await slots.WaitAsync(stop);
        try
        {
            await Check(sensor, stop);
        }
        finally
        {
            slots.Release();
        }
    }

    private async Task Check(Sensor sensor, CancellationToken stop)
    {
        Probe result;
        try
        {
            result = await probe.Check(sensor, stop);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            log.LogWarning(e, "Checking {Sensor} failed", sensor.Name);
            result = Probe.Down("The check could not run");
        }
        finally
        {
            lock (gate)
            {
                busy.Remove(sensor.Id);
            }
        }

        lock (gate)
        {
            // deleted or edited while we were checking
            if (file.Read().Sensors.Contains(sensor))
            {
                Record(sensor, StateOf(sensor), Flip(sensor, result));
            }
        }
    }

    // for something that should be off, no answer is good news
    private static Probe Flip(Sensor sensor, Probe result)
    {
        if (!sensor.Invert)
        {
            return result;
        }
        return result.Ok
            ? Probe.Down("Responding, but expected no response")
            : new Probe(true, 0, "Not responding, as expected");
    }

    private void Record(Sensor sensor, SensorState state, Probe result)
    {
        var now = Now;
        state.Checked = now;
        state.AddSample(now, result);
        if (result.Reading is not null)
        {
            KeepReading(state, result.Reading, now);
        }
        hasSamples = true;
        if (result.Ok)
        {
            RecordAnswer(sensor, state, result, now);
        }
        else
        {
            RecordMiss(sensor, state, result, now);
        }
        state.DropOldReadings(now);
    }

    // also when a part of it is broken, it did answer
    private static void KeepReading(SensorState state, DeviceReading reading, DateTime now)
    {
        state.Reading = reading;
        state.ReadAt = now;
        if (reading.Cpu is { } cpu)
        {
            state.AddReading(now, "cpu", Math.Round(cpu, 1));
        }
        foreach (var host in reading.Hosts.Where(host => host.Reading.Cpu is not null))
        {
            state.AddReading(now, HostCpu + host.Name, Math.Round(host.Reading.Cpu!.Value, 1));
        }
    }

    private void RecordAnswer(Sensor sensor, SensorState state, Probe result, DateTime now)
    {
        var parts = result.Parts?.Where(part => part.IsWatched(sensor)).ToList() ?? [];
        var before = state.Status;
        state.Status = result.Warn ? "warn" : "up";
        state.Ms = result.Ms;
        state.Note = result.Note;
        state.Parts = parts.Count > 0 ? parts : null;
        state.Fails = 0;
        state.FailedAt = null;
        AddReadings(sensor, state, result, parts, now);

        if (before == "down")
        {
            state.Log(now, "up", $"Back up after {SensorNotes.Span(now - (state.Since ?? now))} down");
            state.Back = now;
            CheckBehind(sensor);
        }
        if (before == state.Status)
        {
            return;
        }

        if (state.Status == "warn")
        {
            state.Log(now, "warn", result.Note ?? "Warning");
        }
        state.Since = now;
        Changed();
    }

    // they were waiting on this one, so see if they're back too
    private void CheckBehind(Sensor sensor)
    {
        foreach (var other in Behind(sensor.Id).Where(other => StateOf(other).Status == "down"))
        {
            checkSoon.Add(other.Id);
        }
    }

    private static void AddReadings(Sensor sensor, SensorState state, Probe result, List<ProbePart> parts, DateTime now)
    {
        foreach (var part in parts)
        {
            if (ProbePart.Number(part.Key, part.Now) is { } number)
            {
                state.AddReading(now, part.Key, number);
            }
        }

        // a drive has no parts, its number is in the note
        if (sensor.Kind == "disk" && ProbePart.Number("space", result.Note) is { } free)
        {
            state.AddReading(now, "space", free);
        }
    }

    private void RecordMiss(Sensor sensor, SensorState state, Probe result, DateTime now)
    {
        state.Fails++;
        state.FailedAt ??= now;
        state.Ms = null;
        state.Note = result.Note ?? "No response";
        state.Parts = null;

        // one lost ping isn't an outage, unless the next check is an hour away
        var enough = sensor.DownAfter ?? (sensor.Every >= 3600 ? 1 : 2);
        if (state.Status == "down" || state.Fails < enough)
        {
            return;
        }
        state.Status = "down";
        state.Since = state.FailedAt;
        state.Log(now, "down", state.Note);
        Changed();
    }

    // everything that depends on it, also through others
    private List<Sensor> Behind(string id)
    {
        var found = new List<Sensor>();
        var seen = new HashSet<string> { id };
        var parents = new Queue<string>([id]);
        while (parents.TryDequeue(out var parent))
        {
            foreach (var sensor in file.Read().Sensors.Where(sensor => sensor.DependsOn == parent && seen.Add(sensor.Id)))
            {
                found.Add(sensor);
                parents.Enqueue(sensor.Id);
            }
        }
        return found;
    }

    // the topmost one it depends on that's down, or only just came back
    private Sensor? DownParent(Sensor sensor, Dictionary<string, Sensor> byId)
    {
        var state = StateOf(sensor);
        if (sensor.Paused || state.Status != "down")
        {
            return null;
        }

        Sensor? found = null;
        var seen = new HashSet<string> { sensor.Id };
        var parent = byId.GetValueOrDefault(sensor.DependsOn ?? "");
        while (parent is not null && seen.Add(parent.Id))
        {
            var above = StateOf(parent);
            var isJustBack = above.Back is { } back && (state.Checked ?? DateTime.MinValue) < back;
            if (!parent.Paused && (above.Status == "down" || isJustBack))
            {
                found = parent;
            }
            parent = byId.GetValueOrDefault(parent.DependsOn ?? "");
        }
        return found;
    }

    private void Changed() => isChanged = true;

    /// <summary>writes sensor-state.json when there's something new</summary>
    public void Flush()
    {
        lock (gate)
        {
            if (!isChanged && !hasSamples)
            {
                return;
            }

            var ids = file.Read().Sensors.Select(sensor => sensor.Id).ToHashSet();
            var all = states.Read();
            foreach (var id in all.States.Keys.Where(id => !ids.Contains(id)).ToList())
            {
                all.States.Remove(id);
            }
            states.Save(all);
            isChanged = false;
            hasSamples = false;
            savedAt = Now;
        }
    }
}
