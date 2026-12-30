using System;
using System.IO;
using System.Text;
using System.Threading;
using RabbidLab.Shared;

namespace RabbidLab.Client;

/// <summary>one PowerShell command at a time, as SYSTEM or as somebody who is signed in</summary>
internal static class ShellTool
{
    private const int LongestCommand = 4000;
    private const string SayFolder = "'" + ShellOutput.FolderMark + "' + (Get-Location).Path";
    private const string Exit = "exit $(if ($LASTEXITCODE) { $LASTEXITCODE } else { 0 })";
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

    // Windows PowerShell only reads UTF-8 when it starts with the mark
    private static readonly Encoding ScriptEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);

    /// <summary>Query has the command and Name the folder the last one ended in, so cd carries over</summary>
    public static AccountAnswer Run(AccountOrder order)
    {
        var command = order.Query ?? "";
        if (command.Trim().Length == 0 || command.Length > LongestCommand)
        {
            return AccountAnswer.Failed(order.Id, $"Enter a command of up to {LongestCommand:N0} characters.");
        }

        var isForUser = string.Equals(order.Space, "user", StringComparison.OrdinalIgnoreCase);
        return isForUser ? RunAsUser(order, command) : RunAsSystem(order, command);
    }

    private static AccountAnswer RunAsSystem(AccountOrder order, string command)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.System);
        var folder = string.IsNullOrWhiteSpace(order.Name) ? home : order.Name!.Trim();
        var name = Path.Combine(Folder.Jobs, "shell-" + Guid.NewGuid().ToString("N"));
        var commandFile = name + ".command.ps1";
        var runnerFile = name + ".ps1";
        var runner = new[]
        {
            "$ProgressPreference = 'SilentlyContinue'",
            "[Console]::OutputEncoding = [Text.Encoding]::UTF8",
            GoTo(folder, home),
            RunFile(commandFile),
            SayFolder,
            Exit,
        };
        try
        {
            Directory.CreateDirectory(Folder.Jobs);
            WriteScripts(commandFile, command, runnerFile, runner);

            var output = new ShellOutput(commandFile);
            var script = new ScriptProcess
            {
                Program = WindowsTool.PowerShell,
                Arguments = $"-NoLogo -NoProfile -NonInteractive -ExecutionPolicy Bypass -OutputFormat Text -File \"{runnerFile}\"",
                Limit = Limit,
                OnLine = output.Add,
            };
            script.Run(CancellationToken.None);
            return Answer(output, folder, script.ExitCode, script.WasStopped);
        }
        catch (IOException e)
        {
            return CouldNotRun(order, e);
        }
        finally
        {
            Delete(commandFile);
            Delete(runnerFile);
        }
    }

    // FullName says who, or it's whoever is signed in first
    private static AccountAnswer RunAsUser(AccountOrder order, string command)
    {
        if (Machine.SessionOf(order.FullName) is not { } session)
        {
            var problem = string.IsNullOrWhiteSpace(order.FullName)
                ? $"Nobody is signed in to {Machine.Name}."
                : $"{order.FullName} is not signed in to {Machine.Name} now.";
            return AccountAnswer.Failed(order.Id, problem);
        }

        using var user = AsUser.Open(session, out var whyNot);
        if (user is null)
        {
            return AccountAnswer.Failed(order.Id, whyNot ?? $"Could not run the command on {Machine.Name}.");
        }

        var folder = string.IsNullOrWhiteSpace(order.Name) ? user.Profile : order.Name!.Trim();

        // their temp folder is theirs, so nothing in it is touched as SYSTEM
        var work = Path.Combine(user.Temp, "RabbidLab-" + Guid.NewGuid().ToString("N"));
        var commandFile = Path.Combine(work, "command.ps1");
        var runnerFile = Path.Combine(work, "run.ps1");
        var outputFile = Path.Combine(work, "out.txt");
        var runner = new[]
        {
            "$ProgressPreference = 'SilentlyContinue'",
            GoTo(folder, user.Profile),
            $"& {{ {RunFile(commandFile)}; {SayFolder} }} | Out-File -LiteralPath '{Quoted(outputFile)}' -Encoding UTF8",
            Exit,
        };
        try
        {
            AsUser.As(user, () =>
            {
                Directory.CreateDirectory(work);
                WriteScripts(commandFile, command, runnerFile, runner);
                return true;
            });

            var line = $"\"{WindowsTool.PowerShell}\" -NoLogo -NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"{runnerFile}\"";
            var ran = AsUser.Run(user, line, user.Profile, Limit);
            if (ran.Error is not null)
            {
                return AccountAnswer.Failed(order.Id, ran.Error);
            }

            var output = AsUser.As(user, () => ReadOutput(outputFile, commandFile));
            return Answer(output, folder, ran.Exit, ran.Late);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return CouldNotRun(order, e);
        }
        finally
        {
            AsUser.As(user, () => DeleteFolder(work));
        }
    }

    private static string GoTo(string folder, string otherwise) =>
        $"try {{ Set-Location -LiteralPath '{Quoted(folder)}' -ErrorAction Stop }} "
        + $"catch {{ Set-Location -LiteralPath '{Quoted(otherwise)}' }}";

    // dot-sourced, so cd is still in effect at the end
    private static string RunFile(string file) =>
        $"try {{ . '{Quoted(file)}' 2>&1 | Out-String -Width 200 -Stream }} catch {{ ($_ | Out-String -Width 200).TrimEnd() }}";

    // PowerShell ends a string at the curly quotes too, so each one is doubled like '
    private static string Quoted(string text)
    {
        var quoted = new StringBuilder(text.Length);
        foreach (var letter in text)
        {
            quoted.Append(letter);
            if (letter is '\'' or '‘' or '’' or '‚' or '‛')
            {
                quoted.Append(letter);
            }
        }

        return quoted.ToString();
    }

    private static void WriteScripts(string commandFile, string command, string runnerFile, string[] runner)
    {
        File.WriteAllText(commandFile, command, ScriptEncoding);
        File.WriteAllText(runnerFile, string.Join("\r\n", runner), ScriptEncoding);
    }

    private static ShellOutput ReadOutput(string file, string commandFile)
    {
        var output = new ShellOutput(commandFile);
        if (File.Exists(file))
        {
            foreach (var line in File.ReadLines(file, Encoding.UTF8))
            {
                output.Add(line);
            }
        }

        return output;
    }

    private static AccountAnswer Answer(ShellOutput output, string folder, int? exitCode, bool wasStopped)
    {
        string? warning = null;
        if (wasStopped)
        {
            warning = $"The command was stopped after {Limit.TotalSeconds:0} seconds.";
        }
        else if (output.IsCut)
        {
            warning = $"The output was cut at {ShellOutput.Most:N0} characters.";
        }

        return new AccountAnswer
        {
            Ok = true,
            Detail = output.ToString(),
            State = string.IsNullOrEmpty(output.Folder) ? folder : output.Folder,
            Exit = exitCode,
            Warning = warning,
        };
    }

    private static AccountAnswer CouldNotRun(AccountOrder order, Exception e) =>
        AccountAnswer.Failed(order.Id, $"Could not run the command on {Machine.Name}: {e.Message.Trim()}");

    private static void Delete(string file)
    {
        try
        {
            File.Delete(file);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // still open in what was stopped, the service sweeps this folder when it starts
        }
    }

    private static bool DeleteFolder(string folder)
    {
        try
        {
            Directory.Delete(folder, recursive: true);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // still open in what was stopped, it's in their own temp folder
            return false;
        }
    }
}
