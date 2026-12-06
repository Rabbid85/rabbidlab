using System.Security.Cryptography;
using System.Text;
using RabbidLab.Client;

namespace RabbidLab.Tests;

/// <summary>How the client recognises a watched program in a file: patterns, the file's hash, and text inside an executable in either encoding.</summary>
public sealed class WatchFilesTests : IDisposable
{
    private static readonly byte[] Program = "MZ"u8.ToArray(); // how every Windows program file starts
    private readonly string dir = Path.Combine(Path.GetTempPath(), "rabbidlab-watchfiles-" + Guid.NewGuid().ToString("N"));

    public WatchFilesTests() => Directory.CreateDirectory(dir);

    public void Dispose()
    {
        try
        {
            Directory.Delete(dir, recursive: true);
        }
        catch (IOException)
        {
            // Left for the temp folder's own cleanup.
        }
    }

    [Theory]
    [InlineData("mimikatz*.exe", "MimiKatz_x64.EXE", true)]
    [InlineData("mimikatz*.exe", "notmimikatz.exe", false)]
    [InlineData("mimikatz*", "mimikatz", true)]
    [InlineData("ping.exe", "PING.EXE", true)]
    [InlineData("ping.exe", "ping.exe.bak", false)]
    [InlineData("a?c", "abc", true)]
    [InlineData("a?c", "abbc", false)]
    [InlineData("*soft*GmbH", "AnyDesk Software GmbH", true)]
    [InlineData("*", "", true)]
    [InlineData("x", null, false)]
    public void A_pattern_matches_with_stars_and_question_marks_whatever_the_case(string pattern, string? text, bool matches) =>
        Assert.Equal(matches, WatchFiles.Like(pattern, text));

    [Fact]
    public void Text_inside_a_program_is_found_plain_or_two_bytes_a_letter_in_any_case_and_across_the_parts_it_is_read_in()
    {
        // The first text ends three bytes into the second 1 MB chunk read; the second is UTF-16, as Windows stores strings in executables.
        var path = Path.Combine(dir, "tool.bin");
        using (var f = File.Create(path))
        {
            f.Write(Program);
            f.Write(new byte[1024 * 1024 - 2 - 20]);
            f.Write(Encoding.ASCII.GetBytes("Watched::MarkerOne-Here"));
            f.Write(new byte[300_000]);
            f.Write(Encoding.Unicode.GetBytes("Second `MarkerTwo` wide"));
            f.Write(new byte[4096]);
        }
        var need = new FileNeed { Hash = true, Texts = ["markertwo", "nothing like this", "watched::markerone-here"], TextsKey = "1" };

        var facts = WatchFiles.Of(path, need);
        var found = facts?.Texts?.Order().ToList();
        var again = WatchFiles.Of(path, need);
        var other = WatchFiles.Of(path, new FileNeed { Texts = ["second `markertwo`"], TextsKey = "2" });

        Assert.NotNull(facts);
        Assert.Equal(["markertwo", "watched::markerone-here"], found);
        Assert.Same(facts, again);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant(), facts.Hash);
        Assert.Equal(["second `markertwo`"], other!.Texts!.Order());
    }

    [Fact]
    public void Text_is_looked_for_in_programs_only_so_a_script_or_a_note_that_names_a_tool_is_not_the_tool()
    {
        var script = Path.Combine(dir, "notes.ps1");
        File.WriteAllText(script, "# How to spot Watched-Marker-One on a computer");
        var program = Path.Combine(dir, "notes.exe");
        File.WriteAllBytes(program, [.. Program, .. Encoding.ASCII.GetBytes(" How to spot Watched-Marker-One on a computer")]);
        var need = new FileNeed { Texts = ["watched-marker-one"], TextsKey = "1" };

        var inScript = WatchFiles.Of(script, need)!;
        var hashed = WatchFiles.Of(script, new FileNeed { Hash = true, Texts = need.Texts, TextsKey = "1" })!;
        var inProgram = WatchFiles.Of(program, need)!;

        Assert.Empty(inScript.Texts!);
        Assert.Empty(hashed.Texts!);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(script))).ToLowerInvariant(), hashed.Hash);
        Assert.Equal(["watched-marker-one"], inProgram.Texts!);
    }

    [Fact]
    public void A_file_that_changes_is_read_again_one_that_is_gone_says_nothing_and_one_on_another_computer_is_never_opened()
    {
        var path = Path.Combine(dir, "a.exe");
        File.WriteAllBytes(path, [.. Program, .. Encoding.ASCII.GetBytes("nothing to see")]);
        var need = new FileNeed { Hash = true, Texts = ["watched-text-here"], TextsKey = "1" };

        var before = WatchFiles.Of(path, need)!.Texts!.Count;
        File.WriteAllBytes(path, [.. Program, .. Encoding.ASCII.GetBytes("function Watched-Text-Here { }  # longer now")]);
        var after = WatchFiles.Of(path, need)!.Texts!.ToList();
        File.Delete(path);

        Assert.Equal(0, before);
        Assert.Equal(["watched-text-here"], after);
        Assert.Null(WatchFiles.Of(path, need));
        Assert.Null(WatchFiles.Of(@"\\127.0.0.1\C$\Windows\System32\ping.exe", need));
    }
}
