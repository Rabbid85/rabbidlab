using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace RabbidLab.Server;

/// <summary>A package's settings once checked: what Check gives Save.</summary>
public sealed record PackageSettings(string? Version, string Path, string? Framework, string? Switches, string? Command, PackageDetection Detect, int TimeLimit,
    List<int> Codes, string Restart, string? Uninstall, List<PackageStep> Steps, List<string> Files);

/// <summary>What an installer on a share says about itself: an MSI's properties, or an EXE's version resource.</summary>
public sealed record PackageRead(string Type, string? Name, string? Version, string? Publisher, string? ProductCode);

/// <summary>MSI, EXE and PowerShell script packages (Software on Devices): checks their settings, and builds the PowerShell a job runs as SYSTEM to install one. The installer and
/// its files are copied from the share to a folder of their own (the computer reads the share as its computer account), the pre-install steps run, the install command runs,
/// its exit code is checked against the success codes, the post-install steps run, and the detection rule must find it. A computer where it is detected first is skipped.</summary>
public static partial class PackageScripts
{
    public const int MaxSteps = 10;
    public const int MaxFiles = 10;
    public const int MaxCodes = 20;
    public static readonly IReadOnlyList<string> Frameworks = ["nsis", "inno", "ishield", "adobe", "odt", "other"];
    public static readonly IReadOnlyList<string> Restarts = ["required", "never", "always"];
    public static readonly IReadOnlyList<string> Detections = ["product", "file", "registry", "script"];

    // \\server\share\folder\file: a server name, then at least one folder or file, nothing a Windows path can't hold.
    [GeneratedRegex(@"^\\\\[A-Za-z0-9][A-Za-z0-9._-]{0,62}(\\[^\\/:*?""<>|\x00-\x1F]{1,120}){2,15}$")]
    private static partial Regex Share();

    [GeneratedRegex(@"^\{[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12}\}$")]
    private static partial Regex ProductCode();

    // C:\Program Files\App\app.exe or %ProgramFiles%\App\app.exe.
    [GeneratedRegex(@"^(%[A-Za-z0-9()_]{2,30}%|[A-Za-z]:)(\\[^\\/:*?""<>|\x00-\x1F]{1,120}){1,15}$")]
    private static partial Regex LocalPath();

    [GeneratedRegex(@"^\d{1,9}(\.\d{1,9}){0,3}$")]
    private static partial Regex VersionShape();

    [GeneratedRegex(@"^(HKLM|HKEY_LOCAL_MACHINE)(\\[^\\\x00-\x1F""]{1,200}){1,20}$", RegexOptions.IgnoreCase)]
    private static partial Regex RegistryKey();

    private static string Extension(string type) => type switch { DeviceApps.Msi => ".msi", DeviceApps.Exe => ".exe", _ => ".ps1" };

    /// <summary>The exit codes that count as success unless set otherwise: an MSI or setup's success, restart required and restart started; a script's 0.</summary>
    public static List<int> UsualCodes(string type) => type == DeviceApps.Script ? [0] : [0, 3010, 1641];

    // One line of text, no longer than most; null when empty.
    private static (string? Text, string? Problem) Line(string? text, int most, string what)
    {
        var t = text?.Trim() ?? "";
        if (t.Length == 0)
        {
            return (null, null);
        }
        return t.Any(char.IsControl) ? (null, $"{what} must be on one line.") : t.Length > most ? (null, $"{what} can be up to {most} characters.") : (t, null);
    }

    private static string? BadShare(string? path, string what, string? extension = null) =>
        string.IsNullOrWhiteSpace(path) ? $"Enter the {what}, such as \\\\server\\share\\folder\\{(extension is null ? "file" : "setup" + extension)}."
        : path.Trim().Length > 260 || !Share().IsMatch(path.Trim()) ? $"Enter the {what} as a path on a file share, such as \\\\server\\share\\folder\\{(extension is null ? "file" : "setup" + extension)}."
        : extension is not null && !path.Trim().EndsWith(extension, StringComparison.OrdinalIgnoreCase) ? $"The {what} must be a {extension} file."
        : null;

    /// <summary>A package's settings, checked, with what an MSI or a script fills in by itself; or why they can't be saved.</summary>
    public static (PackageSettings? Settings, string? Problem) Check(string type, AppForm f)
    {
        var what = type == DeviceApps.Script ? "script path" : "installer path";
        if (BadShare(f.Path, what, Extension(type)) is { } badPath)
        {
            return (null, badPath);
        }
        var path = f.Path!.Trim();
        var (version, p1) = Line(f.Version, 40, "Version");
        var (switches, p2) = Line(f.Switches, 1000, type == DeviceApps.Script ? "Script arguments" : "Silent install switches");
        var (command, p3) = Line(f.Command, 2000, "The command line");
        var (uninstall, p4) = Line(f.Uninstall, 2000, "The uninstall command");
        if (new[] { p1, p2, p3, p4 }.FirstOrDefault(p => p is not null) is { } bad)
        {
            return (null, bad);
        }
        var framework = type == DeviceApps.Msi ? "msi" : type == DeviceApps.Exe ? Frameworks.FirstOrDefault(x => x == f.Framework?.Trim().ToLowerInvariant()) ?? "other" : null;
        var minutes = f.TimeLimit ?? DeviceApps.UsualTimeLimit;
        if (minutes is < 1 or > DeviceScripts.MaxMinutes)
        {
            return (null, $"The time limit can be 1 to {DeviceScripts.MaxMinutes} minutes.");
        }
        var codes = (f.Codes is { Count: > 0 } given ? given : UsualCodes(type)).Distinct().ToList();
        if (codes.Count > MaxCodes)
        {
            return (null, $"You can add up to {MaxCodes} success codes.");
        }
        var restart = Restarts.FirstOrDefault(r => r == (f.Restart ?? "required").Trim().ToLowerInvariant());
        if (restart is null)
        {
            return (null, "Choose a restart behavior.");
        }
        var (detect, badDetect) = Detection(type, f.Detect);
        if (detect is null)
        {
            return (null, badDetect);
        }
        if (type == DeviceApps.Msi && uninstall is null && detect.Type == "product")
        {
            uninstall = $"msiexec /x {detect.Value} /qn";
        }
        List<PackageStep> steps = [];
        foreach (var s in f.Steps ?? [])
        {
            var when = s.When?.Trim().ToLowerInvariant();
            var kind = s.Type?.Trim().ToLowerInvariant();
            if (when is not ("before" or "after") || kind is not ("command" or "powershell"))
            {
                return (null, "A step runs before or after the install, and is a command or PowerShell.");
            }
            var text = (s.Text ?? "").Replace("\r\n", "\n").Trim();
            if (text.Length == 0)
            {
                continue;
            }
            if (kind == "command" ? text.Any(char.IsControl) : text.Any(c => char.IsControl(c) && c is not '\n' and not '\t'))
            {
                return (null, kind == "command" ? "A command step must be on one line." : "A PowerShell step can't hold control characters.");
            }
            if (text.Length > (kind == "command" ? 2000 : 8000))
            {
                return (null, kind == "command" ? "A command step can be up to 2000 characters." : "A PowerShell step can be up to 8000 characters.");
            }
            steps.Add(new PackageStep(when, kind, text));
        }
        if (steps.Count > MaxSteps)
        {
            return (null, $"A package can have up to {MaxSteps} pre- and post-install steps.");
        }
        List<string> files = [];
        foreach (var file in (f.Files ?? []).Select(x => x?.Trim() ?? "").Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (BadShare(file, "file path") is { } badFile)
            {
                return (null, $"{file}: {badFile}");
            }
            if (string.Equals(System.IO.Path.GetFileName(file), System.IO.Path.GetFileName(path), StringComparison.OrdinalIgnoreCase))
            {
                return (null, $"{System.IO.Path.GetFileName(file)} has the same name as the installer.");
            }
            files.Add(file);
        }
        if (files.Count > MaxFiles)
        {
            return (null, $"A package can have up to {MaxFiles} additional files.");
        }
        return (new PackageSettings(version, path, framework, switches, command, detect, minutes, codes, restart, uninstall, steps, files), null);
    }

    private static (PackageDetection? Detect, string? Problem) Detection(string type, PackageDetection? d)
    {
        var kind = Detections.FirstOrDefault(x => x == d?.Type?.Trim().ToLowerInvariant()) ?? (type == DeviceApps.Msi ? "product" : null);
        var value = d?.Value?.Trim() ?? "";
        switch (kind)
        {
            case null:
                return (null, "Choose a detection rule: how Rabbid Lab checks that it is installed.");
            case "product":
                return ProductCode().IsMatch(value) ? (new PackageDetection(kind, value.ToUpperInvariant()), null)
                    : (null, "Enter the MSI product code, such as {12345678-1234-1234-1234-123456789ABC}.");
            case "file":
                if (!LocalPath().IsMatch(value) || value.Length > 260)
                {
                    return (null, "Enter the file to look for, such as C:\\Program Files\\App\\app.exe or %ProgramFiles%\\App\\app.exe.");
                }
                var lowest = d?.Version?.Trim();
                if (!string.IsNullOrEmpty(lowest) && !VersionShape().IsMatch(lowest))
                {
                    return (null, "Enter the minimum version as numbers with dots, such as 24.8 or 1.2.10.6.");
                }
                return (new PackageDetection(kind, value, string.IsNullOrEmpty(lowest) ? null : lowest), null);
            case "registry":
                return RegistryKey().IsMatch(value) ? (new PackageDetection(kind, value), null)
                    : (null, "Enter a registry key under HKEY_LOCAL_MACHINE, such as HKLM\\SOFTWARE\\Vendor\\App.");
            default:
                return BadShare(value, "detection script path", ".ps1") is { } bad ? (null, bad) : (new PackageDetection(kind, value), null);
        }
    }

    private static string Q(string s) => DeviceScripts.Quote(s);

    // Text as base64, so a PowerShell step reaches its own .ps1 exactly as it was typed.
    private static string B64(string s) => Convert.ToBase64String(Encoding.UTF8.GetBytes(s));

    /// <summary>The detection rule as a PowerShell function, Test-Installed, true when the package is on this computer.</summary>
    public static string DetectFunction(PackageDetection d) => d.Type switch
    {
        "product" => $$"""
            function Test-Installed {
                foreach ($root in 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall', 'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall') {
                    if (Test-Path -LiteralPath (Join-Path $root {{Q(d.Value)}})) { return $true }
                }
                return $false
            }
            """,
        "file" => $$"""
            function Test-Installed {
                $file = [Environment]::ExpandEnvironmentVariables({{Q(d.Value)}})
                if (-not (Test-Path -LiteralPath $file -PathType Leaf)) { return $false }
                {{(d.Version is null ? "return $true" : $"$i = (Get-Item -LiteralPath $file).VersionInfo\n    return [version]('{{0}}.{{1}}.{{2}}.{{3}}' -f $i.FileMajorPart, $i.FileMinorPart, $i.FileBuildPart, $i.FilePrivatePart) -ge [version]{Q(Full(d.Version))}")}}
            }
            """,
        "registry" => $$"""
            function Test-Installed { return Test-Path -LiteralPath {{Q("Registry::" + Regex.Replace(d.Value, "^HKLM", "HKEY_LOCAL_MACHINE", RegexOptions.IgnoreCase))}} }
            """,
        _ => $$"""
            function Test-Installed {
                $said = & "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -ExecutionPolicy Bypass -File {{Q(d.Value)}} 2>$null
                return ($LASTEXITCODE -eq 0 -and "$said".Trim().Length -gt 0)
            }
            """,
    };

    // A version with all four parts, so 24.8 compares as 24.8.0.0.
    private static string Full(string v)
    {
        var parts = v.Split('.').ToList();
        while (parts.Count < 4)
        {
            parts.Add("0");
        }
        return string.Join('.', parts);
    }

    /// <summary>The command line built from the installer and its switches, as it runs from the folder it is copied to.</summary>
    public static string CommandLine(DeviceApp a)
    {
        var file = System.IO.Path.GetFileName(a.Path ?? "");
        var more = string.IsNullOrEmpty(a.Switches) ? "" : " " + a.Switches;
        return a.Type switch
        {
            DeviceApps.Msi => $"msiexec /i \"{file}\"{more}",
            DeviceApps.Script => $"powershell -NoProfile -ExecutionPolicy Bypass -File \"{file}\"{more}",
            _ => $"\"{file}\"{more}",
        };
    }

    // A step or the install: a command line through cmd in the package's folder, or a PowerShell step from a .ps1 of its own. Its exit code is in $code.
    private static string Run(PackageStep s, int n) => s.Type == "powershell"
        ? $$"""
            [IO.File]::WriteAllText((Join-Path $work 'step{{n}}.ps1'), [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String('{{B64(s.Text)}}')), [Text.Encoding]::UTF8)
            $code = (Start-Process -FilePath "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe" -ArgumentList ('-NoProfile -ExecutionPolicy Bypass -File "' + (Join-Path $work 'step{{n}}.ps1') + '"') -WorkingDirectory $work -Wait -PassThru -WindowStyle Hidden).ExitCode
            """
        : $$"""
            $code = (Start-Process -FilePath $env:ComSpec -ArgumentList ('/d /s /c "' + {{Q(s.Text)}} + '"') -WorkingDirectory $work -Wait -PassThru -WindowStyle Hidden).ExitCode
            """;

    private static string Steps(IEnumerable<PackageStep> steps, string when, ref int n)
    {
        var sb = new StringBuilder();
        foreach (var s in steps)
        {
            n++;
            var name = $"{(when == "before" ? "Pre-install" : "Post-install")} step {n} ({(s.Type == "powershell" ? "PowerShell" : "command")})";
            sb.Append(Run(s, n)).Append('\n')
              .Append($"if ($code -ne 0) {{ {Q(name + " failed with exit code ")} + $code + '.'; exit 1 }}\n")
              .Append($"{Q(name + " finished.")}\n");
        }
        return sb.ToString();
    }

    /// <summary>The script a job runs to install a package. Already installed (by its detection rule) is a success that changes nothing.</summary>
    public static string Install(DeviceApp a)
    {
        var d = a.Detect ?? new PackageDetection("product", "");
        var codes = a.Codes is { Count: > 0 } c ? c : UsualCodes(a.Type);
        var steps = a.Steps ?? [];
        var n = 0;
        var before = Steps(steps.Where(s => s.When == "before"), "before", ref n);
        var after = Steps(steps.Where(s => s.When == "after"), "after", ref n);
        var install = new PackageStep("install", "command", string.IsNullOrEmpty(a.Command) ? CommandLine(a) : a.Command);
        var restart = a.Restart switch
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
        return $$"""
            $name = {{Q(a.Name)}}
            $source = {{Q(a.Path ?? "")}}
            $files = @({{string.Join(", ", (a.Files ?? []).Select(Q))}})
            $codes = @({{string.Join(", ", codes)}})
            {{DetectFunction(d)}}
            if (Test-Installed) { "$name is already installed on this computer, so nothing was changed."; exit 0 }
            $work = Join-Path $env:ProgramData {{Q(@"Rabbid Lab\Packages\" + a.Id)}}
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
                "Copied the installer{{((a.Files?.Count ?? 0) > 0 ? " and its additional files" : "")}} from the share."
            {{Indent(before)}}
                "Installing $name."
            {{Indent(Run(install, 0))}}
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
            {{Indent(after)}}
                if (-not (Test-Installed)) { "The installer finished, but the detection rule did not find $name on this computer."; exit 1 }
                "$name is installed."
            {{Indent(restart)}}
            } finally {
                Set-Location -LiteralPath $env:SystemRoot
                Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
            }
            """;
    }

    private static string Indent(string text) => string.Join('\n', text.Replace("\r\n", "\n").TrimEnd().Split('\n').Select(l => l.Length == 0 ? l : "    " + l));

    /// <summary>What the installer at this path says about itself, read by the server over the share. Null on anything but Windows, or when it can't be read in time.</summary>
    public static async Task<(PackageRead? Read, string? Problem)> ReadAsync(string path, CancellationToken stop)
    {
        if (!OperatingSystem.IsWindows())
        {
            return (null, "The server can read installers only on Windows.");
        }
        if (BadShare(path, "installer path") is { } bad)
        {
            return (null, bad);
        }
        var work = Task.Run(() => ReadNow(path.Trim()), stop);
        if (await Task.WhenAny(work, Task.Delay(TimeSpan.FromSeconds(15), stop)) != work)
        {
            return (null, "The share did not answer within 15 seconds.");
        }
        return await work;
    }

    private static (PackageRead? Read, string? Problem) ReadNow(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return (null, $"The server could not find {path}, or cannot read the share. It reads it as {Environment.UserDomainName}\\{Environment.MachineName}$.");
            }
            if (path.EndsWith(".msi", StringComparison.OrdinalIgnoreCase))
            {
                var p = Msi.Properties(path, "ProductCode", "ProductName", "ProductVersion", "Manufacturer");
                return p is null ? (null, "The file is not a Windows Installer package the server can open.")
                    : (new PackageRead(DeviceApps.Msi, p["ProductName"], p["ProductVersion"], p["Manufacturer"], p["ProductCode"]?.ToUpperInvariant()), null);
            }
            var info = FileVersionInfo.GetVersionInfo(path);
            var type = path.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase) ? DeviceApps.Script : DeviceApps.Exe;
            return (new PackageRead(type, Clean(info.ProductName), Clean(info.ProductVersion), Clean(info.CompanyName), null), null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return (null, $"The server could not read {path}: {e.Message.Trim()}");
        }
    }

    private static string? Clean(string? s)
    {
        var t = string.Concat((s ?? "").Where(c => !char.IsControl(c))).Trim();
        return t.Length == 0 ? null : t.Length > 80 ? t[..80] : t;
    }

    // Windows Installer's database functions, to read an .msi's Property table without installing it.
    private static class Msi
    {
        [DllImport("msi.dll", CharSet = CharSet.Unicode)]
        private static extern uint MsiOpenDatabaseW(string path, IntPtr persist, out IntPtr db);

        [DllImport("msi.dll", CharSet = CharSet.Unicode)]
        private static extern uint MsiDatabaseOpenViewW(IntPtr db, string query, out IntPtr view);

        [DllImport("msi.dll")]
        private static extern uint MsiViewExecute(IntPtr view, IntPtr record);

        [DllImport("msi.dll")]
        private static extern uint MsiViewFetch(IntPtr view, out IntPtr record);

        [DllImport("msi.dll", CharSet = CharSet.Unicode)]
        private static extern uint MsiRecordGetStringW(IntPtr record, uint field, StringBuilder value, ref uint size);

        [DllImport("msi.dll")]
        private static extern uint MsiCloseHandle(IntPtr handle);

        public static Dictionary<string, string?>? Properties(string path, params string[] names)
        {
            if (MsiOpenDatabaseW(path, IntPtr.Zero, out var db) != 0) // IntPtr.Zero: read only
            {
                return null;
            }
            try
            {
                return names.ToDictionary(n => n, n => One(db, n));
            }
            finally
            {
                MsiCloseHandle(db);
            }
        }

        private static string? One(IntPtr db, string name)
        {
            if (MsiDatabaseOpenViewW(db, $"SELECT `Value` FROM `Property` WHERE `Property`='{name}'", out var view) != 0)
            {
                return null;
            }
            try
            {
                if (MsiViewExecute(view, IntPtr.Zero) != 0 || MsiViewFetch(view, out var record) != 0)
                {
                    return null;
                }
                try
                {
                    uint size = 512;
                    var text = new StringBuilder((int)size);
                    return MsiRecordGetStringW(record, 1, text, ref size) == 0 ? Clean(text.ToString()) : null;
                }
                finally
                {
                    MsiCloseHandle(record);
                }
            }
            finally
            {
                MsiCloseHandle(view);
            }
        }
    }
}
