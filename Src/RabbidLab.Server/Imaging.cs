using System.Security.Cryptography;
using System.Text.Json;

namespace RabbidLab.Server;

/// <summary>A block: steps that more than one setup can use. Changing a block changes every setup with it.</summary>
public sealed class SetupBlock
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public List<JobPart> Steps { get; set; } = [];
    public string? By { get; set; }
    public DateTime Changed { get; set; }
}

/// <summary>A setup (Imaging): blocks of steps, in order, that set a computer up. With an image it also puts Windows on new computers and on ones that are reimaged; without one it runs on computers that have Windows.</summary>
public sealed class Setup
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string? About { get; set; }

    /// <summary>The image it installs (Images), by id.</summary>
    public string? Image { get; set; }
    public List<string> Blocks { get; set; } = [];
    public string? By { get; set; }
    public DateTime Changed { get; set; }
}

public sealed class ImagingFile
{
    public List<SetupBlock> Blocks { get; set; } = [];
    public List<Setup> Setups { get; set; } = [];
}

/// <summary>A block as the setup page sends it: a block it already has (by id, with its name and steps as they are now), or a new one.</summary>
public sealed record ImagingBlockForm(string? Id, string? Name, List<JobPart>? Steps);

/// <summary>A setup as its page sends it, with its blocks. Saving it saves the blocks too.</summary>
public sealed record ImagingSetupForm(string? Id, string? Name, string? About, List<ImagingBlockForm>? Blocks, string? Image = null);

/// <summary>Imaging's setups and the blocks they share as they are kept, in imaging.json. Changing them is Imaging's; a job that reimages computers reads them here.</summary>
public sealed class SetupStore(DataFolder folder)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    internal JsonFile<ImagingFile> File { get; } = folder.Json<ImagingFile>("imaging.json", Json);

    public IReadOnlyList<Setup> All()
    {
        lock (File.Gate)
        {
            return [.. File.Read().Setups.OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase)];
        }
    }

    public IReadOnlyList<SetupBlock> Blocks()
    {
        lock (File.Gate)
        {
            return [.. File.Read().Blocks.OrderBy(b => b.Name, StringComparer.OrdinalIgnoreCase)];
        }
    }

    public Setup? Find(string? id)
    {
        lock (File.Gate)
        {
            return File.Read().Setups.FirstOrDefault(s => s.Id == id);
        }
    }

    /// <summary>A setup's steps, block after block, in order.</summary>
    public List<JobPart> Steps(Setup setup)
    {
        lock (File.Gate)
        {
            var blocks = File.Read().Blocks;
            return [.. setup.Blocks.Select(id => blocks.FirstOrDefault(b => b.Id == id)).OfType<SetupBlock>().SelectMany(b => b.Steps)];
        }
    }
}

/// <summary>Adding, changing and deleting setups and their blocks. Their steps are job steps (Jobs), checked the same way, and a setup runs as a job run (JobRunner.RunSteps).</summary>
public sealed class Imaging(SetupStore store, TimeProvider clock, Jobs jobs, Images images)
{
    public const int MaxSetups = 100;
    public const int MaxBlocks = 200;
    public const int MaxBlocksInSetup = 10;
    public const int MaxStepsInBlock = 20;
    public const int MaxStepsInSetup = 60;
    public const int MaxName = 80;
    public const int MaxAbout = 200;

    /// <summary>The prefix of a setup's runs in the job history: setup-id.</summary>
    public const string RunPrefix = "setup-";

    private readonly JsonFile<ImagingFile> file = store.File;

    /// <summary>Every step the form would save, new or changed blocks with the steps the page sent: for checking what someone may save before it is saved.</summary>
    public static List<JobPart> StepsOf(ImagingSetupForm form) => [.. (form.Blocks ?? []).SelectMany(b => b.Steps ?? [])];

    /// <summary>Adds a setup, or changes the one with this id, and its blocks: new ones are made, the ones it has are changed. Returns the setup, or why it can't be saved.</summary>
    public (Setup? Setup, string? Problem) Save(ImagingSetupForm form, string by, string? make = null)
    {
        var name = form.Name?.Trim() ?? "";
        if (name.Length == 0)
        {
            return (null, "Name is required.");
        }
        if (name.Length > MaxName || (form.About?.Trim().Length ?? 0) > MaxAbout)
        {
            return (null, name.Length > MaxName ? $"Names can be up to {MaxName} characters." : $"The description can be up to {MaxAbout} characters.");
        }
        var blocks = form.Blocks ?? [];
        if (blocks.Count == 0)
        {
            return (null, "Add at least one block.");
        }
        if (blocks.Count > MaxBlocksInSetup)
        {
            return (null, $"A setup can have up to {MaxBlocksInSetup} blocks.");
        }
        if (blocks.Where(b => !string.IsNullOrEmpty(b.Id)).GroupBy(b => b.Id).Any(g => g.Count() > 1))
        {
            return (null, "A block can be in a setup only once.");
        }
        foreach (var b in blocks)
        {
            if (BlockProblem(b) is { } problem)
            {
                return (null, problem);
            }
        }
        if (blocks.Sum(b => b.Steps!.Count) > MaxStepsInSetup)
        {
            return (null, $"A setup can have up to {MaxStepsInSetup} steps.");
        }
        if (!string.IsNullOrEmpty(form.Image) && images.Find(form.Image) is null)
        {
            return (null, "That image no longer exists. Select another one.");
        }
        lock (file.Gate)
        {
            var f = file.Read();
            if (f.Setups.Any(s => s.Id != form.Id && string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase)))
            {
                return (null, $"A setup named {name} already exists.");
            }
            var setup = f.Setups.FirstOrDefault(s => s.Id == form.Id);
            if (setup is null && !string.IsNullOrEmpty(form.Id))
            {
                return (null, "That setup no longer exists.");
            }
            if (setup is null && f.Setups.Count >= MaxSetups)
            {
                return (null, $"You can have up to {MaxSetups} setups.");
            }
            if (blocks.FirstOrDefault(b => !string.IsNullOrEmpty(b.Id) && f.Blocks.All(x => x.Id != b.Id)) is not null)
            {
                return (null, "One of its blocks no longer exists.");
            }
            var named = blocks.Select(b => (b.Id, Name: b.Name!.Trim())).ToList();
            if (named.GroupBy(b => b.Name, StringComparer.OrdinalIgnoreCase).Any(g => g.Count() > 1))
            {
                return (null, "Two of its blocks have the same name.");
            }
            var taken = named.Where(b => f.Blocks.Any(x => x.Id != b.Id && string.Equals(x.Name, b.Name, StringComparison.OrdinalIgnoreCase))).Select(b => b.Name).FirstOrDefault();
            if (taken is not null)
            {
                return (null, $"Another block is named {taken}.");
            }
            if (f.Blocks.Count + blocks.Count(b => string.IsNullOrEmpty(b.Id)) > MaxBlocks)
            {
                return (null, $"You can have up to {MaxBlocks} blocks.");
            }
            var now = clock.GetUtcNow().UtcDateTime;
            List<string> ids = [];
            foreach (var b in blocks)
            {
                var block = f.Blocks.FirstOrDefault(x => x.Id == b.Id);
                if (block is null)
                {
                    block = new SetupBlock { Id = NewId() };
                    f.Blocks.Add(block);
                }
                var steps = b.Steps!.Select(jobs.Kept).ToList();
                if (block.Name != b.Name!.Trim() || JsonSerializer.Serialize(block.Steps) != JsonSerializer.Serialize(steps))
                {
                    (block.Name, block.Steps, block.By, block.Changed) = (b.Name!.Trim(), steps, by, now);
                }
                ids.Add(block.Id);
            }
            if (setup is null)
            {
                setup = new Setup { Id = make ?? NewId() };
                f.Setups.Add(setup);
            }
            var about = form.About?.Trim();
            (setup.Name, setup.About, setup.Image, setup.Blocks, setup.By, setup.Changed) = (name, string.IsNullOrEmpty(about) ? null : about, string.IsNullOrEmpty(form.Image) ? null : form.Image, ids, by, now);
            file.Save(f);
            return (setup, null);
        }
    }

    private string? BlockProblem(ImagingBlockForm b)
    {
        var name = b.Name?.Trim() ?? "";
        if (name.Length == 0 || name.Length > MaxName)
        {
            return name.Length == 0 ? "Each block needs a name." : $"Block names can be up to {MaxName} characters.";
        }
        var steps = b.Steps ?? [];
        if (steps.Count == 0)
        {
            return $"Add at least one step to {name}.";
        }
        if (steps.Count > MaxStepsInBlock)
        {
            return $"A block can have up to {MaxStepsInBlock} steps.";
        }
        foreach (var step in steps)
        {
            // A setup runs on computers: scanning the network and waking computers are job steps for the server.
            if (!Jobs.RunsOnComputers(step.Kind ?? ""))
            {
                return "A setup can only have steps that run on computers.";
            }
            if (step.Kind == Jobs.Reimage)
            {
                return "A setup cannot reimage a computer. Add the Reimage step to a job.";
            }
            if (jobs.StepProblem(step) is { } problem)
            {
                return problem;
            }
        }
        return null;
    }

    /// <summary>Deletes a setup. Its blocks stay, for the other setups and for setups made later.</summary>
    public Setup? Delete(string id)
    {
        lock (file.Gate)
        {
            var f = file.Read();
            var setup = f.Setups.FirstOrDefault(s => s.Id == id);
            if (setup is null)
            {
                return null;
            }
            f.Setups.Remove(setup);
            file.Save(f);
            return setup;
        }
    }

    /// <summary>Deletes a block no setup uses. Returns the block, or why it can't be deleted.</summary>
    public (SetupBlock? Block, string? Problem) DeleteBlock(string id)
    {
        lock (file.Gate)
        {
            var f = file.Read();
            var block = f.Blocks.FirstOrDefault(b => b.Id == id);
            if (block is null)
            {
                return (null, "That block no longer exists.");
            }
            if (f.Setups.FirstOrDefault(s => s.Blocks.Contains(id)) is { } user)
            {
                return (null, $"The setup {user.Name} uses this block. Remove it from every setup first.");
            }
            f.Blocks.Remove(block);
            file.Save(f);
            return (block, null);
        }
    }

    private static string NewId() => Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant();
}
