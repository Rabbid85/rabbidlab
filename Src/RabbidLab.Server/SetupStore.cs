namespace RabbidLab.Server;

/// <summary>steps that setups share, changing a block changes every setup that has it</summary>
public sealed class SetupBlock
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public List<JobPart> Steps { get; set; } = [];
    public string? By { get; set; }
    public DateTime Changed { get; set; }
}

/// <summary>blocks of steps that set a computer up, and with an image it puts Windows on it too</summary>
public sealed class Setup
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string? About { get; set; }

    /// <summary>id of the image it installs</summary>
    public string? Image { get; set; }

    /// <summary>block ids, first one runs first</summary>
    public List<string> Blocks { get; set; } = [];

    public string? By { get; set; }
    public DateTime Changed { get; set; }
}

public sealed class ImagingFile
{
    public List<SetupBlock> Blocks { get; set; } = [];
    public List<Setup> Setups { get; set; } = [];
}

/// <summary>the setups and their blocks, saved in imaging.json. Jobs read them here, Imaging changes them</summary>
public sealed class SetupStore(DataFolder folder)
{
    internal JsonFile<ImagingFile> File { get; } = folder.Json<ImagingFile>("imaging.json", JsonStyle.Indented);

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

    /// <summary>every step of a setup, in the order they run</summary>
    public List<JobPart> Steps(Setup setup)
    {
        lock (File.Gate)
        {
            var blocks = File.Read().Blocks;
            return [.. setup.Blocks
                .Select(id => blocks.FirstOrDefault(b => b.Id == id))
                .OfType<SetupBlock>()
                .SelectMany(block => block.Steps)];
        }
    }
}
