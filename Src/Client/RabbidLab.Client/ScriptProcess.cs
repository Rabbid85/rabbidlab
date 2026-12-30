using System;
using System.Diagnostics;
using System.Text;
using System.Threading;

namespace RabbidLab.Client;

/// <summary>runs a script without a window, hands over what it writes line by line, and ends it at its time limit</summary>
internal sealed class ScriptProcess
{
    private static readonly TimeSpan KillLimit = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan LastOutput = TimeSpan.FromSeconds(5);

    public string Program { get; set; } = "";
    public string Arguments { get; set; } = "";
    public Encoding Encoding { get; set; } = Encoding.UTF8;
    public TimeSpan Limit { get; set; }

    /// <summary>gets the output and the errors, from two threads</summary>
    public Action<string> OnLine { get; set; } = _ => { };

    /// <summary>true when it was still running at its limit, or when the service stopped</summary>
    public bool WasStopped { get; private set; }

    /// <summary>null when it was stopped</summary>
    public int? ExitCode { get; private set; }

    public void Run(CancellationToken stop)
    {
        using var process = new Process { StartInfo = StartInfo() };

        // not disposed, a line can still come in while we leave
        var streams = new CountdownEvent(2);
        process.OutputDataReceived += (_, e) => Take(e.Data, streams);
        process.ErrorDataReceived += (_, e) => Take(e.Data, streams);

        var watch = Stopwatch.StartNew();
        process.Start();

        // a script that asks something gets no answer instead of waiting for one
        process.StandardInput.Close();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        while (!process.WaitForExit(500))
        {
            if (stop.IsCancellationRequested || watch.Elapsed > Limit)
            {
                WasStopped = true;
                End(process);
                break;
            }
        }

        // something it started can hold the output open for as long as it runs
        streams.Wait(LastOutput);
        process.CancelOutputRead();
        process.CancelErrorRead();
        if (!WasStopped)
        {
            ExitCode = process.ExitCode;
        }
    }

    private ProcessStartInfo StartInfo()
    {
        var start = WindowsTool.Hidden(Program, Arguments);
        start.WorkingDirectory = WindowsTool.System32;
        start.RedirectStandardInput = true;
        start.RedirectStandardOutput = true;
        start.RedirectStandardError = true;
        start.StandardOutputEncoding = Encoding;
        start.StandardErrorEncoding = Encoding;
        return start;
    }

    private void Take(string? line, CountdownEvent streams)
    {
        // null is the end of the stream
        if (line is null)
        {
            streams.Signal();
        }
        else
        {
            OnLine(line);
        }
    }

    private static void End(Process process)
    {
        WindowsTool.EndTree(process.Id, KillLimit);
        if (!process.HasExited)
        {
            WindowsTool.Kill(process);
        }

        process.WaitForExit((int) KillLimit.TotalMilliseconds);
    }
}
