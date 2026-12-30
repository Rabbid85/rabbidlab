using System.Text.Json;

namespace RabbidLab.Server;

/// <summary>a block from the setup page, no id means it's new</summary>
public sealed record ImagingBlockForm(string? Id, string? Name, List<JobPart>? Steps);

/// <summary>a setup from its page, saving it saves its blocks too</summary>
public sealed record ImagingSetupForm(string? Id, string? Name, string? About, List<ImagingBlockForm>? Blocks, string? Image = null);

/// <summary>saving and deleting setups and their blocks</summary>
public sealed class Imaging(SetupStore store, TimeProvider clock, Jobs jobs, Images images)
{
    public const int MaxSetups = 100;
    public const int MaxBlocks = 200;
    public const int MaxBlocksInSetup = 10;
    public const int MaxStepsInBlock = 20;
    public const int MaxStepsInSetup = 60;
    public const int MaxName = 80;
    public const int MaxAbout = 200;

    /// <summary>a setup's runs are kept in the job history as setup-id</summary>
    public const string RunPrefix = "setup-";

    private readonly JsonFile<ImagingFile> file = store.File;

    /// <summary>json can have an empty block or step in its lists</summary>
    public static ImagingSetupForm WithoutEmpty(ImagingSetupForm form) => form with
    {
        Blocks = form.Blocks?
            .Where(block => block is not null)
            .Select(block => block with { Steps = block.Steps?.Where(step => step is not null).ToList() })
            .ToList(),
    };

    /// <summary>every step the form would save</summary>
    public static List<JobPart> StepsOf(ImagingSetupForm form) => [.. (form.Blocks ?? []).SelectMany(b => b.Steps ?? [])];

    /// <summary>add a setup or change the one with this id</summary>
    public (Setup? Setup, string? Problem) Save(ImagingSetupForm form, string by, string? newId = null)
    {
        if (BadForm(form) is { } bad)
        {
            return (null, bad);
        }

        lock (file.Gate)
        {
            var saved = file.Read();
            if ((BadSetup(saved, form) ?? BadBlocks(saved, form.Blocks!)) is { } problem)
            {
                return (null, problem);
            }

            var setup = saved.Setups.FirstOrDefault(s => s.Id == form.Id);
            if (setup is null)
            {
                setup = new Setup { Id = newId ?? Ids.New() };
                saved.Setups.Add(setup);
            }

            setup.Name = form.Name!.Trim();
            setup.About = PlainText.Trimmed(form.About);
            setup.Image = string.IsNullOrEmpty(form.Image) ? null : form.Image;
            setup.Blocks = [.. form.Blocks!.Select(block => SaveBlock(saved, block, by))];
            setup.By = by;
            setup.Changed = clock.GetUtcNow().UtcDateTime;
            file.Save(saved);
            return (setup, null);
        }
    }

    private string SaveBlock(ImagingFile saved, ImagingBlockForm form, string by)
    {
        var block = saved.Blocks.FirstOrDefault(b => b.Id == form.Id);
        if (block is null)
        {
            block = new SetupBlock { Id = Ids.New() };
            saved.Blocks.Add(block);
        }

        var name = form.Name!.Trim();
        var steps = form.Steps!.Select(jobs.Kept).ToList();
        if (block.Name != name || JsonSerializer.Serialize(block.Steps) != JsonSerializer.Serialize(steps))
        {
            block.Name = name;
            block.Steps = steps;
            block.By = by;
            block.Changed = clock.GetUtcNow().UtcDateTime;
        }
        return block.Id;
    }

    // what's wrong with the form by itself
    private string? BadForm(ImagingSetupForm form)
    {
        var name = form.Name?.Trim() ?? "";
        if (name.Length == 0)
        {
            return "Name is required.";
        }
        if (name.Length > MaxName)
        {
            return $"Names can be up to {MaxName} characters.";
        }
        if (form.About?.Trim().Length > MaxAbout)
        {
            return $"The description can be up to {MaxAbout} characters.";
        }

        var blocks = form.Blocks ?? [];
        if (blocks.Count == 0)
        {
            return "Add at least one block.";
        }
        if (blocks.Count > MaxBlocksInSetup)
        {
            return $"A setup can have up to {MaxBlocksInSetup} blocks.";
        }

        var ids = blocks.Where(HasId).Select(b => b.Id).ToList();
        if (ids.Distinct().Count() < ids.Count)
        {
            return "A block can be in a setup only once.";
        }
        if (blocks.Select(BadBlock).FirstOrDefault(problem => problem is not null) is { } badBlock)
        {
            return badBlock;
        }
        if (blocks.Sum(b => b.Steps!.Count) > MaxStepsInSetup)
        {
            return $"A setup can have up to {MaxStepsInSetup} steps.";
        }

        var imageGone = !string.IsNullOrEmpty(form.Image) && images.Find(form.Image) is null;
        return imageGone ? "That image no longer exists. Select another one." : null;
    }

    private string? BadBlock(ImagingBlockForm block)
    {
        var name = block.Name?.Trim() ?? "";
        if (name.Length == 0)
        {
            return "Each block needs a name.";
        }
        if (name.Length > MaxName)
        {
            return $"Block names can be up to {MaxName} characters.";
        }

        var steps = block.Steps ?? [];
        if (steps.Count == 0)
        {
            return $"Add at least one step to {name}.";
        }
        if (steps.Count > MaxStepsInBlock)
        {
            return $"A block can have up to {MaxStepsInBlock} steps.";
        }
        return steps.Select(BadStep).FirstOrDefault(problem => problem is not null);
    }

    private string? BadStep(JobPart step)
    {
        // scans and wake-ups run on the server
        if (!Jobs.RunsOnComputers(step.Kind ?? ""))
        {
            return "A setup can only have steps that run on computers.";
        }
        if (step.Kind == Jobs.Reimage)
        {
            return "A setup cannot reimage a computer. Add the Reimage step to a job.";
        }
        return jobs.StepProblem(step);
    }

    private static string? BadSetup(ImagingFile saved, ImagingSetupForm form)
    {
        var name = form.Name!.Trim();
        if (saved.Setups.Any(s => s.Id != form.Id && SameName(s.Name, name)))
        {
            return $"A setup named {name} already exists.";
        }
        if (saved.Setups.Any(s => s.Id == form.Id))
        {
            return null;
        }
        if (!string.IsNullOrEmpty(form.Id))
        {
            return "That setup no longer exists.";
        }
        return saved.Setups.Count >= MaxSetups ? $"You can have up to {MaxSetups} setups." : null;
    }

    private static string? BadBlocks(ImagingFile saved, List<ImagingBlockForm> blocks)
    {
        if (blocks.Where(HasId).Any(block => saved.Blocks.All(b => b.Id != block.Id)))
        {
            return "One of its blocks no longer exists.";
        }

        var names = blocks.Select(b => b.Name!.Trim()).ToList();
        if (names.Distinct(StringComparer.OrdinalIgnoreCase).Count() < names.Count)
        {
            return "Two of its blocks have the same name.";
        }

        var taken = blocks.FirstOrDefault(block => saved.Blocks.Any(b => b.Id != block.Id && SameName(b.Name, block.Name!.Trim())));
        if (taken is not null)
        {
            return $"Another block is named {taken.Name!.Trim()}.";
        }

        var added = blocks.Count(block => !HasId(block));
        return saved.Blocks.Count + added > MaxBlocks ? $"You can have up to {MaxBlocks} blocks." : null;
    }

    private static bool HasId(ImagingBlockForm block) => !string.IsNullOrEmpty(block.Id);

    private static bool SameName(string one, string other) => string.Equals(one, other, StringComparison.OrdinalIgnoreCase);

    /// <summary>its blocks stay, other setups may use them</summary>
    public Setup? Delete(string id)
    {
        lock (file.Gate)
        {
            var saved = file.Read();
            if (saved.Setups.FirstOrDefault(s => s.Id == id) is not { } setup)
            {
                return null;
            }

            saved.Setups.Remove(setup);
            file.Save(saved);
            return setup;
        }
    }

    /// <summary>only a block no setup uses</summary>
    public (SetupBlock? Block, string? Problem) DeleteBlock(string id)
    {
        lock (file.Gate)
        {
            var saved = file.Read();
            if (saved.Blocks.FirstOrDefault(b => b.Id == id) is not { } block)
            {
                return (null, "That block no longer exists.");
            }
            if (saved.Setups.FirstOrDefault(s => s.Blocks.Contains(id)) is { } user)
            {
                return (null, $"The setup {user.Name} uses this block. Remove it from every setup first.");
            }

            saved.Blocks.Remove(block);
            file.Save(saved);
            return (block, null);
        }
    }
}
