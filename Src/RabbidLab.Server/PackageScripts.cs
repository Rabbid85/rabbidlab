using System.Text;
using System.Text.RegularExpressions;

namespace RabbidLab.Server;

/// <summary>the PowerShell that installs an MSI, EXE or script package from a share</summary>
public static class PackageScripts
{
    /// <summary>what runs, from the folder the installer is copied to</summary>
    public static string CommandLine(DeviceApp app)
    {
        if (!string.IsNullOrEmpty(app.Command))
        {
            return app.Command;
        }

        var file = Path.GetFileName(app.Path);
        var switches = string.IsNullOrEmpty(app.Switches) ? "" : $" {app.Switches}";
        return app.Type switch
        {
            DeviceApps.Msi => $"msiexec /i \"{file}\"{switches}",
            DeviceApps.Script => $"powershell -NoProfile -ExecutionPolicy Bypass -File \"{file}\"{switches}",
            _ => $"\"{file}\"{switches}",
        };
    }

    public static string Install(DeviceApp app)
    {
        var name = DeviceScripts.Quote(app.Name);
        var source = DeviceScripts.Quote(app.Path!);
        var work = DeviceScripts.Quote($@"Rabbid Lab\Packages\{app.Id}");
        var files = string.Join(", ", (app.Files ?? []).Select(DeviceScripts.Quote));
        var codes = string.Join(", ", app.Codes!);
        var copied = app.Files is { Count: > 0 } ? " and its additional files" : "";

        var steps = app.Steps ?? [];
        var before = steps.Where(s => s.When == "before").ToList();
        var after = steps.Where(s => s.When == "after").ToList();

        return $$"""
            $name = {{name}}
            $source = {{source}}
            $files = @({{files}})
            $codes = @({{codes}})
            {{DetectFunction(app.Detect!)}}
            if (Test-Installed) { "$name is already installed on this computer, so nothing was changed."; exit 0 }
            $work = Join-Path $env:ProgramData {{work}}
            Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
            New-Item -ItemType Directory -Path $work -Force | Out-Null
            try {
                foreach ($file in @($source) + $files) {
                    try { Copy-Item -LiteralPath $file -Destination $work -Force -ErrorAction Stop }
                    catch {
                        "Could not copy ${file}: $($_.Exception.Message.Trim())"
                        "This computer reads the share as its computer account, $env:USERDOMAIN\$env:COMPUTERNAME$. Give Domain Computers read access to the share and the folder."
                        exit 1
                    }
                }
                "Copied the installer{{copied}} from the share."
            {{Indent(RunSteps(before, 1))}}
                "Installing $name."
            {{Indent(RunCommand(CommandLine(app)))}}
                if ($code -notin $codes) {
                    $why = switch ($code) {
                        1602 { 'The install was cancelled.' }
                        1603 { 'A fatal error occurred during the install. The Windows Installer log has the details.' }
                        1618 { 'Another install is running on this computer. Try again in a few minutes.' }
                        1619 { 'The installer could not be opened.' }
                        1625 { 'Group Policy on this computer does not allow this install.' }
                        1638 { 'Another version of this product is already installed.' }
                        default { '' }
                    }
                    "The install failed with exit code $code (0x$('{0:X8}' -f $code)). $why".Trim()
                    exit 1
                }
                $exit = $code
                "The installer finished with exit code $exit."
            {{Indent(RunSteps(after, before.Count + 1))}}
                if (-not (Test-Installed)) { "The installer finished, but the detection rule did not find $name on this computer."; exit 1 }
                "$name is installed."
            {{Indent(Restart(app.Restart))}}
            } finally {
                Set-Location -LiteralPath $env:SystemRoot
                Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
            }
            """;
    }

    private static string RunSteps(List<PackageStep> steps, int firstNumber)
    {
        var script = new StringBuilder();
        foreach (var (index, step) in steps.Index())
        {
            var number = firstNumber + index;
            var when = step.When == "before" ? "Pre-install" : "Post-install";
            var title = $"{when} step {number} ({(step.Type == "powershell" ? "PowerShell" : "command")})";

            script.Append(step.Type == "powershell" ? RunPowerShell(step.Text, number) : RunCommand(step.Text)).Append('\n');
            script.Append($"if ($code -ne 0) {{ {DeviceScripts.Quote($"{title} failed with exit code ")} + $code + '.'; exit 1 }}\n");
            script.Append($"{DeviceScripts.Quote($"{title} finished.")}\n");
        }
        return script.ToString();
    }

    // base64, so quotes and line breaks arrive the way they were typed
    private static string RunPowerShell(string text, int number)
    {
        var encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(text));
        return $$"""
            [IO.File]::WriteAllText((Join-Path $work 'step{{number}}.ps1'), [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String('{{encoded}}')), [Text.Encoding]::UTF8)
            $code = (Start-Process -FilePath "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe" -ArgumentList ('-NoProfile -ExecutionPolicy Bypass -File "' + (Join-Path $work 'step{{number}}.ps1') + '"') -WorkingDirectory $work -Wait -PassThru -WindowStyle Hidden).ExitCode
            """;
    }

    private static string RunCommand(string command) => $$"""
        $code = (Start-Process -FilePath $env:ComSpec -ArgumentList ('/d /s /c "' + {{DeviceScripts.Quote(command)}} + '"') -WorkingDirectory $work -Wait -PassThru -WindowStyle Hidden).ExitCode
        """;

    private static string Restart(string? restart) => restart switch
    {
        "always" => """
            "Restarting the computer in 5 minutes to finish."
            & "$env:SystemRoot\System32\shutdown.exe" /r /t 300 /d p:4:2 /c "Rabbid Lab installed $name. This computer restarts in 5 minutes. Save your work."
            """,
        "never" => """if ($exit -in 3010, 1641) { "Windows needs a restart to finish installing $name. The restart behavior is Never restart, so it was not restarted." }""",
        _ => """
            if ($exit -eq 3010) { "Windows needs a restart to finish installing $name. Restart the computer when convenient." }
            elseif ($exit -eq 1641) { "The installer started a restart to finish installing $name." }
            """,
    };

    /// <summary>the detection rule as Test-Installed, true when it's on the computer</summary>
    public static string DetectFunction(PackageDetection rule) => rule.Type switch
    {
        "product" => DetectProduct(rule.Value),
        "file" => DetectFile(rule.Value, rule.Version),
        "registry" => DetectRegistryKey(rule.Value),
        _ => DetectByScript(rule.Value),
    };

    private static string DetectProduct(string productCode) => $$"""
        function Test-Installed {
            foreach ($root in 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall', 'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall') {
                if (Test-Path -LiteralPath (Join-Path $root {{DeviceScripts.Quote(productCode)}})) { return $true }
            }
            return $false
        }
        """;

    private static string DetectFile(string path, string? lowestVersion)
    {
        var check = "return $true";
        if (lowestVersion is not null)
        {
            check = $$"""
                $i = (Get-Item -LiteralPath $file).VersionInfo
                return [version]('{0}.{1}.{2}.{3}' -f $i.FileMajorPart, $i.FileMinorPart, $i.FileBuildPart, $i.FilePrivatePart) -ge [version]{{DeviceScripts.Quote(FourParts(lowestVersion))}}
                """;
        }

        return $$"""
            function Test-Installed {
                $file = [Environment]::ExpandEnvironmentVariables({{DeviceScripts.Quote(path)}})
                if (-not (Test-Path -LiteralPath $file -PathType Leaf)) { return $false }
            {{Indent(check)}}
            }
            """;
    }

    private static string DetectRegistryKey(string key)
    {
        var path = "Registry::" + Regex.Replace(key, "^HKLM", "HKEY_LOCAL_MACHINE", RegexOptions.IgnoreCase);
        return $$"""
            function Test-Installed { return Test-Path -LiteralPath {{DeviceScripts.Quote(path)}} }
            """;
    }

    private static string DetectByScript(string path) => $$"""
        function Test-Installed {
            $said = & "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -ExecutionPolicy Bypass -File {{DeviceScripts.Quote(path)}} 2>$null
            return ($LASTEXITCODE -eq 0 -and "$said".Trim().Length -gt 0)
        }
        """;

    // PowerShell says 24.8 is lower than 24.8.0.0
    private static string FourParts(string version)
    {
        var parts = version.Split('.');
        return string.Join('.', parts.Concat(Enumerable.Repeat("0", 4 - parts.Length)));
    }

    private static string Indent(string text)
    {
        var lines = text.Replace("\r\n", "\n").TrimEnd().Split('\n');
        return string.Join('\n', lines.Select(line => line.Length == 0 ? line : $"    {line}"));
    }
}
