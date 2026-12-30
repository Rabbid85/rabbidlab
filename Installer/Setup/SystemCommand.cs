using System;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace RabbidLab.Setup;

/// <summary>runs the tools in System32 with no window</summary>
internal static class SystemCommand
{
    public const string PowerShell = @"WindowsPowerShell\v1.0\powershell.exe";

    public sealed class Result
    {
        public int Code;
        public string Output;
        public string Error;
    }

    /// <summary>logs it, and throws when the exit code isn't one of okCodes (0 when none are given)</summary>
    public static void Run(SetupLog log, string exe, string args, params int[] okCodes)
    {
        var result = Launch(exe, args);
        var said = (result.Output + result.Error).Trim();
        log.Write($"> {exe} {args} ({result.Code}) {said}");

        var worked = okCodes.Length == 0 ? result.Code == 0 : okCodes.Contains(result.Code);
        if (!worked)
        {
            throw new InvalidOperationException($"The command {exe} {args.Split(' ')[0]} failed with exit code {result.Code}. {said}");
        }
    }

    public static Result Launch(string exe, string args)
    {
        var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, exe), args)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        using var process = Process.Start(info);

        // both at once, a full pipe nobody reads hangs the program
        var error = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return new Result
        {
            Code = process.ExitCode,
            Output = output,
            Error = error.Result,
        };
    }

    /// <summary>'one', 'two' for a PowerShell command</summary>
    public static string PowerShellList(params string[] values) =>
        string.Join(", ", values.Select(value => "'" + value.Replace("'", "''") + "'"));
}
