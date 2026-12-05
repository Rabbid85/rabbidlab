using System.Security.Cryptography;
using System.Text;
using RabbidLab.Client;

namespace RabbidLab.Tests;

/// <summary>How the client recognises a watched program in a file: patterns, the file's hash, and text inside it however it is written.</summary>
public sealed class WatchFilesTests : IDisposable
{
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
    public void Text_inside_a_file_is_found_plain_or_two_bytes_a_letter_in_any_case_and_across_the_parts_it_is_read_in()
    {
        // The first text ends three bytes into the second megabyte read; the second is written as Windows writes text in programs.
        var path = Path.Combine(dir, "tool.bin");
        using (var f = File.Create(path))
        {
            f.Write(new byte[1024 * 1024 - 21]);
            f.Write(Encoding.ASCII.GetBytes("SekurLSA::LogonPasswords"));
            f.Write(new byte[300_000]);
            f.Write(Encoding.Unicode.GetBytes("Benjamin DELPY `GentilKiwi`"));
            f.Write(new byte[4096]);
        }
        var need = new FileNeed { Hash = true, Texts = ["gentilkiwi", "nothing like this", "sekurlsa::logonpasswords"], TextsKey = "1" };

        var facts = WatchFiles.Of(path, need);
        var found = facts?.Texts?.Order().ToList();
        var again = WatchFiles.Of(path, need);
        var other = WatchFiles.Of(path, new FileNeed { Texts = ["delpy"], TextsKey = "2" });

        Assert.NotNull(facts);
        Assert.Equal(["gentilkiwi", "sekurlsa::logonpasswords"], found);
        Assert.Same(facts, again);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant(), facts.Hash);
        Assert.Equal(["delpy"], other!.Texts!.Order());
    }

    [Fact]
    public void A_file_that_changes_is_read_again_and_one_that_is_gone_says_nothing()
    {
        var path = Path.Combine(dir, "a.exe");
        File.WriteAllText(path, "nothing to see");
        var need = new FileNeed { Hash = true, Texts = ["watched-text-here"], TextsKey = "1" };

        var before = WatchFiles.Of(path, need)!.Texts!.Count;
        File.WriteAllText(path, "function Watched-Text-Here { }  # longer now");
        var after = WatchFiles.Of(path, need)!.Texts!.ToList();
        File.Delete(path);

        Assert.Equal(0, before);
        Assert.Equal(["watched-text-here"], after);
        Assert.Null(WatchFiles.Of(path, need));
    }
}
