using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed class FakeBootTools(string data) : IBootTools
{
    public bool Supported { get; set; } = true;

    public bool Installed { get; set; } = true;

    public bool Signed { get; set; } = true;

    public bool Fail { get; set; }

    public string? Fingerprint { get; set; } = "the key";

    public List<string> Ran { get; } = [];

    public List<string> Folders { get; } = [];

    public string Script { get; private set; } = "";

    public string ServerJson { get; private set; } = "";

    public string? Adk() => Installed ? Path.Combine(data, "adk") : null;

    public string? Key() => Fingerprint;

    public string? Tool()
    {
        var tool = Directory.CreateDirectory(Path.Combine(data, "imaging-tool")).FullName;
        var exe = Path.Combine(tool, "RabbidLab-Imaging.exe");
        if (!File.Exists(exe))
        {
            File.WriteAllText(exe, "the tool");
        }

        return tool;
    }

    public Task Download(string url, string to, CancellationToken stop) => File.WriteAllTextAsync(to, url, stop);

    public Task<bool> FromMicrosoft(string file, CancellationToken stop) => Task.FromResult(Signed);

    public Task<int> Run(string program, string arguments, Action<string> line, TimeSpan limit, CancellationToken stop)
    {
        if (!arguments.Contains("make.cmd", StringComparison.Ordinal))
        {
            Ran.Add(Path.GetFileName(program));
            Installed = Ran.Contains("adkwinpesetup.exe");
            return Task.FromResult(0);
        }

        var work = Folders[^1];
        Script = File.ReadAllText(Path.Combine(work, "make.cmd"));
        ServerJson = File.ReadAllText(Path.Combine(work, "tool", "server.json"));
        line("##Opening the boot image");
        if (Fail)
        {
            line("Error: 5");
            line("[===   40.0%   ]");
            return Task.FromResult(12);
        }

        File.WriteAllText(Path.Combine(work, "imaging.iso"), "the iso");
        File.WriteAllText(Path.Combine(work, "imaging-2023.iso"), "the 2023 iso");
        File.WriteAllText(Path.Combine(work, "boot.wim"), "the wim");
        return Task.FromResult(0);
    }

    public string WorkFolder()
    {
        var folder = Directory.CreateDirectory(Path.Combine(data, "work-" + Guid.NewGuid().ToString("N"))).FullName;
        Folders.Add(folder);
        return folder;
    }
}
