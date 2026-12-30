using System.IO.Compression;
using RabbidLab.Setup;

namespace RabbidLab.Tests;

/// <summary>how Setup replaces the program's files, and what it leaves when it removes them</summary>
public sealed class SetupFilesTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "rabbidlab-setup-" + Guid.NewGuid().ToString("N"));
    private readonly List<string> log = [];

    public SetupFilesTests() => Directory.CreateDirectory(folder);

    public void Dispose()
    {
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private string At(string name) => Path.Combine(folder, name);

    private void Write(string name, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(At(name))!);
        File.WriteAllText(At(name), text);
    }

    private string[] FilesLeft() => [.. Directory.GetFiles(folder, "*", SearchOption.AllDirectories)
        .Select(file => Path.GetRelativePath(folder, file).Replace('\\', '/'))
        .Order(StringComparer.Ordinal)];

    private FileSwap Update()
    {
        var swap = new FileSwap(folder, log.Add);
        foreach (var name in new[] { "a.dll", "wwwroot/new/page.js", "b.dll" })
        {
            swap.Add(name, path => File.WriteAllText(path, "new"));
        }

        return swap;
    }

    [Fact]
    public void New_files_replace_the_earlier_ones_and_nothing_else_is_left()
    {
        Write("a.dll", "old");
        Write("b.dll", "old");
        Write("console.json", "settings");

        var swap = Update();
        Assert.Equal("old", File.ReadAllText(At("a.dll")));

        swap.Commit();

        Assert.Equal(["a.dll", "b.dll", "console.json", "wwwroot/new/page.js"], FilesLeft());
        Assert.Equal("new", File.ReadAllText(At("a.dll")));
        Assert.Equal("settings", File.ReadAllText(At("console.json")));
    }

    [Fact]
    public void A_file_that_stays_in_use_puts_every_earlier_file_back()
    {
        // only Windows refuses to move an open file
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        Write("a.dll", "old");
        Write("b.dll", "old");
        var swap = Update();
        IOException problem;
        using (File.Open(At("b.dll"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            problem = Assert.Throws<IOException>(swap.Commit);
        }

        Assert.Contains(At("b.dll"), problem.Message);
        Assert.Equal(["a.dll", "b.dll"], FilesLeft());
        Assert.Equal("old", File.ReadAllText(At("a.dll")));
        Assert.Equal("old", File.ReadAllText(At("b.dll")));
        Assert.False(Directory.Exists(At("wwwroot")));
        Assert.Contains(log, line => line.Contains("The earlier files are in place."));
    }

    [Fact]
    public void A_name_that_leads_out_of_the_folder_is_left_out()
    {
        var swap = new FileSwap(At("program"), log.Add);
        swap.Add("../outside.dll", _ => Assert.Fail("It was written."));
        swap.Commit();

        Assert.Empty(FilesLeft());
    }

    [Fact]
    public void Only_an_empty_folder_or_an_earlier_installation_is_taken()
    {
        Assert.Null(ProgramFolder.Problem(At("new")));
        Assert.Null(ProgramFolder.Problem(folder));

        // left by an installation that did not finish
        Write("Setup/install.log", "log");
        Assert.Null(ProgramFolder.Problem(folder));

        Write("notes.txt", "mine");
        Assert.Contains("already contains other files", ProgramFolder.Problem(folder));

        Write("RabbidLab.Server.exe", "server");
        Assert.Null(ProgramFolder.Problem(folder));
    }

    [Fact]
    public void Without_the_program_only_what_Setup_put_there_is_removed()
    {
        string[] own =
        [
            "RabbidLab.Server.dll",
            "wwwroot/index.html",
            "LICENSE.txt",
            "RISK-NOTICE.txt",
            "console.json",
            "Setup/install.log",
        ];
        foreach (var name in own)
        {
            Write(name, "x");
        }

        Write("wwwroot/mine.txt", "mine");
        using var payload = Payload("RabbidLab.Server.dll", "RabbidLab.Server.exe", "wwwroot/index.html");

        Assert.Contains("not part of Rabbid Lab", ProgramFolder.Remove(folder, payload, log.Add));
        Assert.Equal(["wwwroot/mine.txt"], FilesLeft());

        File.Delete(At("wwwroot/mine.txt"));
        Assert.Null(ProgramFolder.Remove(folder, payload, log.Add));
        Assert.False(Directory.Exists(folder));
    }

    [Theory]
    [InlineData("/Port=8420", "port", "8420")]
    [InlineData("-dir:\"C:\\Rabbid Lab\"", "dir", "C:\\Rabbid Lab")]
    [InlineData("/QUIET", "quiet", "")]
    public void A_switch_is_a_name_and_a_value(string arg, string name, string value) =>
        Assert.Equal((name, value), CommandLine.Split(arg));

    [Theory]
    [InlineData("/quiet", "/quiet")]
    [InlineData("/dir=C:\\Rabbid Lab\\", "\"/dir=C:\\Rabbid Lab\\\\\"")]
    [InlineData("/name=a \"b\"", "\"/name=a \\\"b\\\"\"")]
    public void An_argument_reaches_the_next_program_as_it_was(string arg, string quoted) =>
        Assert.Equal(quoted, CommandLine.Quote(arg));

    private static ZipArchive Payload(params string[] names)
    {
        var bytes = new MemoryStream();
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var name in names)
            {
                zip.CreateEntry(name);
            }
        }

        return new ZipArchive(bytes);
    }
}
