using System.Text;
using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed class FakeInstallerShare : InstallerShare
{
    public Dictionary<string, string> Files { get; } = new(StringComparer.OrdinalIgnoreCase);

    public override Stream Open(string path) =>
        Files.TryGetValue(path, out var text)
            ? new MemoryStream(Encoding.UTF8.GetBytes(text))
            : throw new FileNotFoundException("There is no such file.", path);

    public override bool Has(string path) => Files.ContainsKey(path);

    public override async Task Put(string path, Func<Stream, Task> write)
    {
        using var to = new MemoryStream();
        await write(to);
        Files.Add(path, Encoding.UTF8.GetString(to.ToArray()));
    }
}
