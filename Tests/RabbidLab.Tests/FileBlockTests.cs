using System.ComponentModel;
using System.Diagnostics;
using RabbidLab.Client;

namespace RabbidLab.Tests;

/// <summary>blocking the file of a watched program, and unblocking it again</summary>
public sealed class FileBlockTests : IDisposable
{
    private readonly string folder = Path.Combine(AppContext.BaseDirectory, "fileblock-" + Guid.NewGuid().ToString("N"));
    private readonly string program;
    private readonly string list;

    public FileBlockTests()
    {
        Directory.CreateDirectory(folder);
        program = Path.Combine(folder, "tool.exe");
        list = Path.Combine(folder, "blocked.json");
        File.Copy(Path.Combine(Environment.SystemDirectory, "where.exe"), program);
    }

    public void Dispose() => Directory.Delete(folder, recursive: true);

    // where.exe ends right away, it only says how it's used
    private bool Starts()
    {
        try
        {
            var how = new ProcessStartInfo(program, "/?") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
            using var started = Process.Start(how)!;
            started.StandardOutput.ReadToEnd();
            started.WaitForExit();
            return true;
        }
        catch (Win32Exception e) when (e.NativeErrorCode == 5)
        {
            return false;
        }
    }

    // /H is a second name for a file, /J a folder that leads to another one
    private static void MakeLink(string kind, string link, string target)
    {
        var how = new ProcessStartInfo("cmd.exe", $"/c mklink {kind} \"{link}\" \"{target}\"") { UseShellExecute = false, CreateNoWindow = true };
        using var made = Process.Start(how)!;
        made.WaitForExit();
    }

    [Fact]
    public void A_blocked_file_cannot_be_started_until_it_is_unblocked()
    {
        Assert.True(Starts());

        Assert.True(FileBlock.Block(program));
        Assert.False(Starts());
        Assert.NotEmpty(File.ReadAllBytes(program));

        // twice is still one block
        Assert.True(FileBlock.Block(program));
        Assert.True(FileBlock.Unblock(program));
        Assert.True(Starts());
    }

    [Fact]
    public void A_file_with_a_second_name_a_Windows_file_and_a_share_are_left_alone()
    {
        var second = Path.Combine(folder, "second.exe");
        MakeLink("/H", second, program);
        Assert.True(File.Exists(second));

        Assert.False(FileBlock.Block(second));
        Assert.True(Starts());
        Assert.False(FileBlock.Block(Path.Combine(Environment.SystemDirectory, "where.exe")));
        Assert.False(FileBlock.Block(@"\\localhost\share\tool.exe"));
        Assert.False(FileBlock.Block(Path.Combine(folder, "missing.exe")));
    }

    [Fact]
    public void A_folder_that_leads_somewhere_else_is_not_followed()
    {
        var link = Path.Combine(folder, "link");
        var real = Path.Combine(folder, "real");
        Directory.CreateDirectory(real);
        File.Copy(program, Path.Combine(real, "tool.exe"));
        MakeLink("/J", link, real);
        Assert.True(File.Exists(Path.Combine(link, "tool.exe")));

        Assert.False(FileBlock.Block(Path.Combine(link, "tool.exe")));
        Directory.Delete(link);
    }

    [Fact]
    public void What_was_blocked_is_remembered_and_unblocked_once_no_program_needs_it()
    {
        var blocked = new WatchBlocked(list);
        Assert.True(blocked.Block(new BlockedFile { Program = "one", Path = program }));
        Assert.True(blocked.Block(new BlockedFile { Program = "two", Path = program }));

        // the client restarted
        blocked = new WatchBlocked(list);
        blocked.Keep(file => file.Program == "two");
        Assert.False(Starts());

        blocked.Keep(_ => false);
        Assert.True(Starts());
        Assert.Equal("[]", File.ReadAllText(list));
    }

    [Fact]
    public void A_file_that_could_not_be_blocked_is_not_on_the_list()
    {
        var blocked = new WatchBlocked(list);
        Assert.False(blocked.Block(new BlockedFile { Program = "one", Path = Path.Combine(folder, "missing.exe") }));
        Assert.Equal("[]", File.ReadAllText(list));
    }

    [Fact]
    public void An_allowed_file_is_known_by_its_hash_and_an_allowed_command_by_every_word()
    {
        var file = new WatchAllowed { Path = @"C:\Tools\remote.exe", Hash = "AB12" };
        Assert.True(file.Covers(@"D:\Other\copy.exe", () => "ab12", null));
        Assert.False(file.Covers(@"C:\Tools\remote.exe", () => "ffff", null));

        // no hash, it was too big to read
        var big = new WatchAllowed { Path = @"C:\Tools\remote.exe" };
        Assert.True(big.Covers(@"c:\tools\REMOTE.exe", () => throw new InvalidOperationException("not needed"), null));

        var command = new WatchAllowed { Path = @"C:\Windows\powershell.exe", Command = "powershell -File backup.ps1" };
        Assert.True(command.Covers(@"C:\Windows\powershell.exe", () => null, "powershell -File backup.ps1 "));
        Assert.False(command.Covers(@"C:\Windows\powershell.exe", () => null, "powershell -File other.ps1"));
        Assert.False(command.Covers(@"C:\Windows\powershell.exe", () => null, null));
    }

    [Fact]
    public void A_list_that_cannot_be_written_leaves_the_old_one_whole()
    {
        Assert.True(JsonFile.TryWrite(list, new List<object> { "first" }));

        // it goes wrong at the second one, by then the first is written
        Assert.False(JsonFile.TryWrite(list, new List<object> { "second", new Version(1, 0) }));

        Assert.Equal("first", Assert.Single(JsonFile.Read<List<object>>(list)!));
    }
}
