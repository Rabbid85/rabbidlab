using System.Security.Cryptography;
using System.Text;
using RabbidLab.Client;

namespace RabbidLab.Tests;

/// <summary>what the client can tell about a file, that's how it knows a watched program</summary>
public sealed class WatchFilesTests : IDisposable
{
    // how every Windows program starts
    private static readonly byte[] Program = "MZ"u8.ToArray();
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
            // Windows clears the temp folder in time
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
        // it's read a megabyte at a time, the first text ends three bytes into the second one
        var path = Path.Combine(dir, "tool.bin");
        using (var file = File.Create(path))
        {
            file.Write(Program);
            file.Write(new byte[1024 * 1024 - 2 - 20]);
            file.Write(Encoding.ASCII.GetBytes("Watched::MarkerOne-Here"));
            file.Write(new byte[300_000]);
            file.Write(Encoding.Unicode.GetBytes("Second `MarkerTwo` wide"));
            file.Write(new byte[4096]);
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

    [Fact]
    public void A_file_somebody_has_to_themselves_is_looked_at_again_once_they_let_go()
    {
        var path = Path.Combine(dir, "busy.exe");
        File.Copy(Path.Combine(Environment.SystemDirectory, "where.exe"), path);
        var need = new FileNeed { Signer = true, Hash = true, Texts = ["where"], TextsKey = "1" };

        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var busy = WatchFiles.Of(path, need)!;
            Assert.Empty(busy.Names);
            Assert.Null(busy.Hash);
            Assert.True(new WatchedFile("busy.exe", path, need).IsClosedToUs);
        }

        var free = WatchFiles.Of(path, need)!;

        Assert.Contains("where.exe", free.Names);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant(), free.Hash);
        Assert.Equal(["where"], free.Texts!);
        Assert.False(new WatchedFile("busy.exe", path, need).IsClosedToUs);
    }

    [Fact]
    public void Who_signed_a_program_is_known_once_nobody_is_writing_to_it_anymore()
    {
        var path = Path.Combine(dir, "signed.bin");
        File.Copy(typeof(object).Assembly.Location, path);
        var need = new FileNeed { Signer = true };

        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
        {
            Assert.False(WatchFiles.Of(path, need)!.HasSigner);
        }

        var facts = WatchFiles.Of(path, need)!;

        Assert.True(facts.HasSigner);
        Assert.False(string.IsNullOrWhiteSpace(facts.Signer));
    }

    [Theory]
    [InlineData("MZ")]
    [InlineData("var")]
    public void A_big_file_without_a_signature_still_gets_its_hash_from_the_first_byte_on(string start)
    {
        var path = Path.Combine(dir, "big.bin");
        using (var file = File.Create(path))
        {
            file.Write(Encoding.ASCII.GetBytes(start));
            file.SetLength(FileSignature.LargestScript + 1);
        }

        var facts = WatchFiles.Of(path, new FileNeed { Signer = true, Hash = true })!;

        Assert.True(facts.HasSigner);
        Assert.Null(facts.Signer);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant(), facts.Hash);
    }

    [Theory]
    [InlineData("[ZoneTransfer]\r\nZoneId=3\r\nHostUrl=https://example.com/tool.exe\r\n", "https://example.com/tool.exe")]
    [InlineData("[ZoneTransfer]\r\nZoneId=3\r\nHostUrl=about:internet\r\n", "the internet")]
    [InlineData("[ZoneTransfer]\r\nZoneId=1\r\n", "another computer on the network")]
    [InlineData("[ZoneTransfer]\r\nZoneId=0\r\n", null)]
    [InlineData(null, null)]
    public void Where_a_file_came_from_is_what_Windows_wrote_down(string? mark, string? source)
    {
        var path = Path.Combine(dir, "download.exe");
        File.WriteAllBytes(path, Program);
        if (mark is not null)
        {
            File.WriteAllText(path + ":Zone.Identifier", mark);
        }

        Assert.Equal(source, FileOrigin.Source(path));
    }
}
