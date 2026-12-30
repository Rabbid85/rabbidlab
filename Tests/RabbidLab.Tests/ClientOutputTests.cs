using RabbidLab.Client;

namespace RabbidLab.Tests;

/// <summary>what the Windows client keeps of a script's output and of a typed command's</summary>
public sealed class ClientOutputTests
{
    [Fact]
    public void The_folder_a_command_ended_in_survives_output_that_is_cut()
    {
        var output = new ShellOutput(@"C:\Work\typed.ps1");
        for (var line = 0; line < ShellOutput.Most / 1000 + 5; line++)
        {
            output.Add(new string('x', 1000));
        }

        output.Add(ShellOutput.FolderMark + @"C:\Users\Public");

        Assert.True(output.IsCut);
        Assert.Equal(@"C:\Users\Public", output.Folder);
        Assert.InRange(output.ToString().Length, 1, ShellOutput.Most);
    }

    [Fact]
    public void An_error_names_the_command_and_not_the_file_it_ran_from()
    {
        var output = new ShellOutput(@"C:\Work\typed.ps1");
        output.Add(@"At C:\Work\typed.ps1:1 char:1");

        Assert.Equal("At command:1 char:1", output.ToString());
        Assert.False(output.IsCut);
        Assert.Null(output.Folder);
    }

    [Fact]
    public void A_long_script_output_keeps_its_start_and_its_end()
    {
        var output = new JobOutput();
        for (var line = 1; line <= 50_000; line++)
        {
            output.Add($"line {line}");
        }

        var text = output.ToString();
        Assert.StartsWith("line 1\r\n", text);
        Assert.Contains("[... output truncated ...]", text);
        Assert.EndsWith("line 50000", text);
    }

    [Fact]
    public void An_output_the_server_refuses_is_sent_again_shorter()
    {
        var text = "first " + new string('x', 100_000) + " last";
        var shorter = JobOutput.Shorten(text, 50_000);

        Assert.InRange(shorter.Length, 50_000, 50_100);
        Assert.StartsWith("first ", shorter);
        Assert.EndsWith(" last", shorter);
        Assert.Same(text, JobOutput.Shorten(text, text.Length));
    }
}
