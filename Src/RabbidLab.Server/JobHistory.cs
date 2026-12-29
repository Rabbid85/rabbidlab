using System.Text.Json;

namespace RabbidLab.Server;

/// <summary>every job's runs, newest first, one file per job in JobRuns</summary>
public sealed class JobHistory(DataFolder folder, TimeProvider clock)
{
    public const int Keep = 100;
    public static readonly TimeSpan KeepFor = TimeSpan.FromDays(90);

    private readonly string directory = Path.Combine(folder.Path, "JobRuns");
    private readonly Lock gate = new();
    private Dictionary<string, List<JobRun>>? byJob;

    public IReadOnlyList<JobRun> Of(string job)
    {
        lock (gate)
        {
            return [.. Loaded().GetValueOrDefault(job) ?? []];
        }
    }

    public JobRun? Find(string id)
    {
        lock (gate)
        {
            return Loaded().Values.SelectMany(runs => runs).FirstOrDefault(run => run.Id == id);
        }
    }

    public IReadOnlyList<JobRun> All()
    {
        lock (gate)
        {
            return [.. Loaded().Values.SelectMany(runs => runs)];
        }
    }

    /// <summary>runs still going, and failed ones waiting for another try</summary>
    public IReadOnlyList<JobRun> Open()
    {
        lock (gate)
        {
            return [.. Loaded().Values.SelectMany(runs => runs).Where(run => run.State == JobRunner.Running || run.Again is not null)];
        }
    }

    /// <summary>the last finished run, and the one going now</summary>
    public (JobRun? Last, JobRun? Going) Latest(string job)
    {
        lock (gate)
        {
            var runs = Loaded().GetValueOrDefault(job) ?? [];
            var last = runs.FirstOrDefault(run => run.State is JobRunner.Done or JobRunner.Failed);
            var going = runs.FirstOrDefault(run => run.State == JobRunner.Running);
            return (last, going);
        }
    }

    public void Add(JobRun run)
    {
        lock (gate)
        {
            var all = Loaded();
            if (!all.TryGetValue(run.Job, out var runs))
            {
                runs = [];
                all[run.Job] = runs;
            }

            runs.Insert(0, run);

            var finished = runs.Where(old => old.State != JobRunner.Running).ToList();
            foreach (var old in finished.Where((old, index) => old.Started < TooOld || index >= Keep))
            {
                runs.Remove(old);
            }

            Write(run.Job, runs);
        }
    }

    /// <summary>write a run you changed</summary>
    public void Save(JobRun run)
    {
        lock (gate)
        {
            if (Loaded().TryGetValue(run.Job, out var runs))
            {
                Write(run.Job, runs);
            }
        }
    }

    private DateTime TooOld => clock.GetUtcNow().UtcDateTime - KeepFor;

    private Dictionary<string, List<JobRun>> Loaded()
    {
        if (byJob is not null)
        {
            return byJob;
        }

        byJob = [];
        if (!Directory.Exists(directory))
        {
            return byJob;
        }

        foreach (var path in Directory.GetFiles(directory, "*.json"))
        {
            try
            {
                Load(path, byJob);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
            {
                // broken file, that job just starts with no history
            }
        }

        return byJob;
    }

    private void Load(string path, Dictionary<string, List<JobRun>> into)
    {
        if (JsonSerializer.Deserialize<List<JobRun>>(File.ReadAllBytes(path), JsonStyle.Compact) is not { } runs)
        {
            return;
        }

        // a deleted job never gets new runs, so nothing else cleans up its file
        if (runs.All(run => run.Started < TooOld))
        {
            File.Delete(path);
            return;
        }

        into[Path.GetFileNameWithoutExtension(path)] = [.. runs.OrderByDescending(run => run.Started)];
    }

    private void Write(string job, List<JobRun> runs)
    {
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, job + ".json");
        File.WriteAllBytes(path + ".tmp", JsonSerializer.SerializeToUtf8Bytes(runs, JsonStyle.Compact));
        File.Move(path + ".tmp", path, overwrite: true);
    }
}
