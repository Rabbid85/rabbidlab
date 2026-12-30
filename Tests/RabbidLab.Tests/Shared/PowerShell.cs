using System.Diagnostics;

namespace RabbidLab.Tests;

/// <summary>Windows PowerShell on the scripts Rabbid Lab writes</summary>
internal static class PowerShell
{
    /// <summary>what is wrong with these scripts, without running them</summary>
    public static async Task<string> ProblemsIn(params string[] scripts)
    {
        if (!OperatingSystem.IsWindows())
        {
            return "";
        }

        const string Parse = "$problems = $null;"
            + "foreach ($text in [Console]::In.ReadToEnd().Split([char] 0)) {"
            + "[void][Management.Automation.Language.Parser]::ParseInput($text, [ref]$null, [ref]$problems);"
            + "$problems | ForEach-Object Message }";
        using var process = Process.Start(new ProcessStartInfo("powershell.exe", ["-NoProfile", "-NonInteractive", "-Command", Parse])
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        })!;
        await process.StandardInput.WriteAsync(string.Join((char) 0, scripts));
        process.StandardInput.Close();
        var problems = await process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync();
        return problems.Trim();
    }
}
