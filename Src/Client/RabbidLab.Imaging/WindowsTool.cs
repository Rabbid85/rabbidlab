using System;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace RabbidLab.Imaging;

/// <summary>one of Windows PE's own programs, with what it said last and how far it is</summary>
internal sealed class WindowsTool(string program, string arguments)
{
    private int percent;

    /// <summary>its problem, when it failed</summary>
    public string LastLine { get; private set; } = "";

    /// <summary>true when it went well</summary>
    public bool Run()
    {
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, program), arguments)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            },
        };
        process.OutputDataReceived += (_, e) => Read(e.Data);
        process.ErrorDataReceived += (_, e) => Read(e.Data);
        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        process.WaitForExit();
        return process.ExitCode == 0;
    }

    /// <summary>says every second how far it is</summary>
    public async Task<bool> RunWithProgress(Func<int, Task> report)
    {
        var work = Task.Run(() => Run());
        while (!work.IsCompleted)
        {
            await report(percent);
            await Task.WhenAny(work, Task.Delay(1000));
        }

        return await work;
    }

    private void Read(string? line)
    {
        if (string.IsNullOrWhiteSpace(line))
        {
            return;
        }

        var progress = Regex.Match(line, @"(\d+)(\.\d+)?%");
        if (progress.Success)
        {
            percent = int.Parse(progress.Groups[1].Value);
        }
        else
        {
            LastLine = line!.Trim();
        }
    }
}
