using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;

namespace RabbidLab.Client;

/// <summary>how one of Windows' own tools ended</summary>
internal sealed class ToolRun
{
    /// <summary>null when it took too long and was stopped</summary>
    public int? ExitCode { get; set; }

    public string Output { get; set; } = "";
    public string Error { get; set; } = "";
}

/// <summary>runs Windows' own tools without a window</summary>
internal static class WindowsTool
{
    /// <summary>the 64-bit System32, also from a 32-bit process</summary>
    public static string System32 { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.Windows),
        Environment.Is64BitOperatingSystem && !Environment.Is64BitProcess ? "Sysnative" : "System32");

    public static string PowerShell { get; } = Path.Combine(System32, "WindowsPowerShell", "v1.0", "powershell.exe");

    public static ToolRun Run(string tool, string arguments, TimeSpan limit)
    {
        var start = Hidden(Path.Combine(System32, tool), arguments);
        start.RedirectStandardOutput = true;
        start.RedirectStandardError = true;

        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit((int) limit.TotalMilliseconds))
        {
            Kill(process);
            return new ToolRun();
        }

        // something it started can hold these open after it's gone
        Task.WaitAll(new Task[] { output, error }, 1000);
        return new ToolRun
        {
            ExitCode = process.ExitCode,
            Output = output.IsCompleted ? output.Result : "",
            Error = error.IsCompleted ? error.Result : "",
        };
    }

    public static Process Start(string program, string arguments) => Process.Start(Hidden(program, arguments))!;

    /// <summary>Windows Installer, it goes on by itself</summary>
    public static void StartInstaller(string arguments, bool isHidden = true)
    {
        var start = Hidden(Path.Combine(System32, "msiexec.exe"), arguments);
        start.CreateNoWindow = isHidden;
        using var installer = Process.Start(start);
    }

    public static ProcessStartInfo Hidden(string program, string arguments) => new(program, arguments)
    {
        UseShellExecute = false,
        CreateNoWindow = true,
    };

    /// <summary>ends a process and everything it started</summary>
    public static void EndTree(int pid, TimeSpan limit)
    {
        try
        {
            using var kill = Start(Path.Combine(System32, "taskkill.exe"), $"/PID {pid} /T /F");
            kill.WaitForExit((int) limit.TotalMilliseconds);
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // gone already
        }
    }

    public static void Kill(Process process)
    {
        try
        {
            process.Kill();
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // gone already
        }
    }
}
