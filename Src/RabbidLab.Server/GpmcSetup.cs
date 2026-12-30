using System.ComponentModel;
using System.Diagnostics;
using System.Security;
using System.Text;
using Microsoft.Win32;

namespace RabbidLab.Server;

/// <summary>installs Group Policy Management on this server. It runs in the background and the page keeps asking how far it is</summary>
public sealed class GpmcSetup(ActivityLog log)
{
    private const int LongestOutput = 4000;
    private const int LongestLogDetail = 500;

    private static readonly TimeSpan TimeLimit = TimeSpan.FromMinutes(30);

    private readonly Lock gate = new();
    private Task? running;
    private bool? ok;
    private bool restart;
    private int? percent;
    private string? output;
    private DateTime? started;
    private DateTime? finished;

    /// <summary>Restart is when it's installed but Windows wants one before it works</summary>
    public sealed record View(
        bool Here,
        bool Can,
        string Command,
        bool Running,
        bool? Ok,
        string? Output,
        DateTime? Started,
        DateTime? Finished,
        string Machine,
        int? Percent,
        bool Restart);

    /// <summary>Text is whatever the command wrote</summary>
    public sealed record Ended(bool Ok, bool Restart, string Text);

    /// <summary>a feature on Windows Server, on Windows 10 and 11 it comes from Windows Update</summary>
    public static string Command => IsServer()
        ? "Install-WindowsFeature -Name GPMC"
        : "Add-WindowsCapability -Online -Name Rsat.GroupPolicy.Management.Tools~~~~0.0.1.0";

    public static bool Can => OperatingSystem.IsWindows() && !Product.InContainer;

    private bool IsRunning => running is { IsCompleted: false };

    public View Now(bool here)
    {
        lock (gate)
        {
            return new View(
                Here: here,
                Can: Can,
                Command: Command,
                Running: IsRunning,
                Ok: ok,
                Output: output,
                Started: started,
                Finished: finished,
                Machine: Environment.MachineName,
                Percent: IsRunning ? percent : null,
                Restart: ok == true && restart && !here);
        }
    }

    /// <summary>false when it's already running</summary>
    public bool Start(string by, string? from)
    {
        lock (gate)
        {
            if (IsRunning)
            {
                return false;
            }

            ok = null;
            restart = false;
            percent = null;
            output = null;
            started = DateTime.UtcNow;
            finished = null;
            running = Task.Run(() => Run(by, from));
            return true;
        }
    }

    private async Task Run(string by, string? from)
    {
        var command = Command;
        var ended = await TryInstall(command);
        lock (gate)
        {
            ok = ended.Ok;
            restart = ended.Restart;
            output = LastPart(ended.Text, LongestOutput);
            finished = DateTime.UtcNow;
        }

        var detail = ended.Text.Length > 0 ? $"{command}: {LastPart(ended.Text, LongestLogDetail)}" : command;
        log.Record(by, from, "users", "gpo.gpmc", Summary(ended), ended.Ok ? "ok" : "failed", detail);
    }

    private async Task<Ended> TryInstall(string command)
    {
        try
        {
            return await Install(command, SetPercent, TimeLimit);
        }
        catch (Exception e) when (e is InvalidOperationException or Win32Exception or TimeoutException or IOException)
        {
            return new Ended(false, false, e.Message);
        }
    }

    private void SetPercent(int value)
    {
        lock (gate)
        {
            percent = value;
        }
    }

    // the end says what went wrong
    private static string LastPart(string text, int longest) => text.Length > longest ? text[^longest..] : text;

    private static string Summary(Ended ended)
    {
        if (!ended.Ok)
        {
            return "Could not install Group Policy Management on this server";
        }

        return ended.Restart
            ? "Installed Group Policy Management on this server. Restart required"
            : "Installed Group Policy Management on this server";
    }

    // in its own runspace, or its progress can't be read. Writes a PCT line for each new percentage and RESULT at the end
    private static string Script(string command) => $$"""
        $ErrorActionPreference = 'Stop'
        $ps = [powershell]::Create()
        [void]$ps.AddScript({{DeviceScripts.Quote(command)}})
        $seen = -1
        $run = $ps.BeginInvoke()
        while (-not $run.IsCompleted) {
            Start-Sleep -Milliseconds 400
            $count = $ps.Streams.Progress.Count
            if ($count) {
                $percent = $ps.Streams.Progress[$count - 1].PercentComplete
                if ($percent -gt $seen -and $percent -le 100) {
                    $seen = $percent
                    "PCT $percent"
                }
            }
        }
        $result = @($ps.EndInvoke($run)) | Select-Object -Last 1
        foreach ($warning in $ps.Streams.Warning) { "$warning" }
        if ($ps.Streams.Error.Count) {
            foreach ($problem in $ps.Streams.Error) { [Console]::Error.WriteLine("$problem") }
            exit 1
        }
        $worked = $null -eq $result -or $null -eq $result.Success -or [bool]$result.Success
        $restart = $null -ne $result -and "$($result.RestartNeeded)" -in 'Yes', 'True'
        "RESULT $worked $restart"
        if (-not $worked) { exit 1 }
        """;

    /// <summary>percent gets every new percentage</summary>
    public static async Task<Ended> Install(string command, Action<int> percent, TimeSpan limit)
    {
        using var process = Process.Start(PowerShell(Script(command))) ?? throw new InvalidOperationException("PowerShell did not start.");
        var reading = ReadOutput(process.StandardOutput, percent);
        var errors = process.StandardError.ReadToEndAsync();
        await WaitForExit(process, limit);

        var ended = await reading;
        var text = $"{ended.Text}\n{(await errors).Trim()}".Trim();
        return new Ended(process.ExitCode == 0 && ended.Ok, ended.Restart, text);
    }

    private static ProcessStartInfo PowerShell(string script)
    {
        var path = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
        var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
        return new ProcessStartInfo(path, $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand {encoded}")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
    }

    // Ok stays false when there was no RESULT line
    private static async Task<Ended> ReadOutput(StreamReader output, Action<int> percent)
    {
        var text = new StringBuilder();
        var isInstalled = false;
        var needsRestart = false;
        while (await output.ReadLineAsync() is { } line)
        {
            var parts = line.Split(' ');
            if (parts is ["PCT", var number] && int.TryParse(number, out var value))
            {
                percent(value);
            }
            else if (parts is ["RESULT", var worked, var restart])
            {
                isInstalled = worked == "True";
                needsRestart = restart == "True";
            }
            else if (line.Trim().Length > 0)
            {
                text.AppendLine(line.Trim());
            }
        }

        return new Ended(isInstalled, needsRestart, text.ToString().Trim());
    }

    private static async Task WaitForExit(Process process, TimeSpan limit)
    {
        using var stop = new CancellationTokenSource(limit);
        try
        {
            await process.WaitForExitAsync(stop.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException($"The installation timed out after {limit.TotalMinutes:0} minutes and was stopped.");
        }
    }

    private static bool IsServer()
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            var type = key?.GetValue("InstallationType") as string;
            return type?.StartsWith("Server", StringComparison.OrdinalIgnoreCase) == true;
        }
        catch (Exception e) when (e is SecurityException or UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }
}
