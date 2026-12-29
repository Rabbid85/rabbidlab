using System.Text.RegularExpressions;

namespace RabbidLab.Server;

/// <summary>how an MSI, EXE or script package installs, already checked</summary>
public sealed partial record PackageSettings
{
    public const int MaxSteps = 10;
    public const int MaxFiles = 10;
    public const int MaxCodes = 20;
    private const int LongestCommand = 2000;
    private const int LongestScript = 8000;

    private static readonly string[] Frameworks = ["nsis", "inno", "ishield", "adobe", "odt", "other"];
    private static readonly string[] Restarts = ["required", "never", "always"];
    private static readonly string[] Detections = ["product", "file", "registry", "script"];

    public string? Version { get; init; }
    public required string Path { get; init; }
    public string? Framework { get; init; }
    public string? Switches { get; init; }
    public string? Command { get; init; }
    public required PackageDetection Detect { get; init; }
    public required int TimeLimit { get; init; }
    public required List<int> Codes { get; init; }
    public required string Restart { get; init; }
    public string? Uninstall { get; init; }
    public required List<PackageStep> Steps { get; init; }
    public required List<string> Files { get; init; }

    [GeneratedRegex(@"^\\\\[A-Za-z0-9][A-Za-z0-9._-]{0,62}(\\[^\\/:*?""<>|\x00-\x1F]{1,120}){2,15}$")]
    private static partial Regex SharePath();

    [GeneratedRegex(@"^\{[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12}\}$")]
    private static partial Regex ProductCode();

    [GeneratedRegex(@"^(%[A-Za-z0-9()_]{2,30}%|[A-Za-z]:)(\\[^\\/:*?""<>|\x00-\x1F]{1,120}){1,15}$")]
    private static partial Regex LocalPath();

    [GeneratedRegex(@"^\d{1,9}(\.\d{1,9}){0,3}$")]
    private static partial Regex VersionNumber();

    [GeneratedRegex(@"^(HKLM|HKEY_LOCAL_MACHINE)(\\[^\\\x00-\x1F""]{1,200}){1,20}$", RegexOptions.IgnoreCase)]
    private static partial Regex RegistryKey();

    /// <summary>exit codes that are fine unless the package says otherwise, 3010 and 1641 just want a restart</summary>
    public static List<int> UsualCodes(string type) => type == DeviceApps.Script ? [0] : [0, 3010, 1641];

    public static (PackageSettings? Settings, string? Problem) Check(string type, AppForm form)
    {
        var isScript = type == DeviceApps.Script;
        var problem = BadPath(form.Path, isScript ? "script path" : "installer path", Extension(type))
            ?? BadLine(form.Version, 40, "Version")
            ?? BadLine(form.Switches, 1000, isScript ? "Script arguments" : "Silent install switches")
            ?? BadLine(form.Command, LongestCommand, "The command line")
            ?? BadLine(form.Uninstall, LongestCommand, "The uninstall command");
        if (problem is not null)
        {
            return (null, problem);
        }

        var minutes = form.TimeLimit ?? DeviceApps.UsualTimeLimit;
        if (minutes is < 1 or > DeviceScripts.MaxMinutes)
        {
            return (null, $"The time limit can be 1 to {DeviceScripts.MaxMinutes} minutes.");
        }

        var codes = form.Codes is { Count: > 0 } typed ? typed.Distinct().ToList() : UsualCodes(type);
        if (codes.Count > MaxCodes)
        {
            return (null, $"You can add up to {MaxCodes} success codes.");
        }

        var restart = OneOf(Restarts, form.Restart ?? "required");
        if (restart is null)
        {
            return (null, "Choose a restart behavior.");
        }

        var (detect, badRule) = CheckDetection(type, form.Detect);
        if (detect is null)
        {
            return (null, badRule);
        }

        var (steps, badStep) = CheckSteps(form.Steps ?? []);
        if (steps is null)
        {
            return (null, badStep);
        }

        var path = form.Path!.Trim();
        var (files, badFile) = CheckFiles(form.Files ?? [], path);
        if (files is null)
        {
            return (null, badFile);
        }

        return (new PackageSettings
        {
            Version = Trimmed(form.Version),
            Path = path,
            Framework = FrameworkOf(type, form.Framework),
            Switches = Trimmed(form.Switches),
            Command = Trimmed(form.Command),
            Detect = detect,
            TimeLimit = minutes,
            Codes = codes,
            Restart = restart,
            Uninstall = Trimmed(form.Uninstall) ?? UsualUninstall(type, detect),
            Steps = steps,
            Files = files,
        }, null);
    }

    private static string? Trimmed(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static string? OneOf(string[] known, string? typed) => known.FirstOrDefault(k => k == typed?.Trim().ToLowerInvariant());

    private static string Extension(string type) => type switch
    {
        DeviceApps.Msi => ".msi",
        DeviceApps.Exe => ".exe",
        _ => ".ps1",
    };

    private static string? FrameworkOf(string type, string? typed) => type switch
    {
        DeviceApps.Msi => "msi",
        DeviceApps.Exe => OneOf(Frameworks, typed) ?? "other",
        _ => null,
    };

    private static string? UsualUninstall(string type, PackageDetection detect) =>
        type == DeviceApps.Msi && detect.Type == "product" ? $"msiexec /x {detect.Value} /qn" : null;

    private static string? BadLine(string? text, int longest, string what)
    {
        var line = text?.Trim() ?? "";
        if (line.Any(char.IsControl))
        {
            return $"{what} must be on one line.";
        }
        return line.Length > longest ? $"{what} can be up to {longest} characters." : null;
    }

    /// <summary>what's wrong with a path on a share, null when it's fine</summary>
    public static string? BadPath(string? path, string what, string? extension = null)
    {
        var example = $"such as \\\\server\\share\\folder\\{(extension is null ? "file" : "setup" + extension)}.";
        if (string.IsNullOrWhiteSpace(path))
        {
            return $"Enter the {what}, {example}";
        }

        var typed = path.Trim();
        if (typed.Length > 260 || !SharePath().IsMatch(typed))
        {
            return $"Enter the {what} as a path on a file share, {example}";
        }
        if (extension is not null && !typed.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
        {
            return $"The {what} must be a {extension} file.";
        }
        return null;
    }

    private static (List<PackageStep>? Steps, string? Problem) CheckSteps(List<PackageStep> typed)
    {
        List<PackageStep> steps = [];
        foreach (var step in typed)
        {
            var when = OneOf(["before", "after"], step.When);
            var type = OneOf(["command", "powershell"], step.Type);
            if (when is null || type is null)
            {
                return (null, "A step runs before or after the install, and is a command or PowerShell.");
            }

            var text = (step.Text ?? "").Replace("\r\n", "\n").Trim();
            if (text.Length == 0)
            {
                continue;
            }
            if (BadStep(type, text) is { } problem)
            {
                return (null, problem);
            }
            steps.Add(new PackageStep(when, type, text));
        }

        return steps.Count > MaxSteps ? (null, $"A package can have up to {MaxSteps} pre- and post-install steps.") : (steps, null);
    }

    private static string? BadStep(string type, string text)
    {
        if (type == "command")
        {
            return BadLine(text, LongestCommand, "A command step");
        }
        if (text.Any(c => char.IsControl(c) && c is not '\n' and not '\t'))
        {
            return "A PowerShell step can't hold control characters.";
        }
        return text.Length > LongestScript ? $"A PowerShell step can be up to {LongestScript} characters." : null;
    }

    private static (List<string>? Files, string? Problem) CheckFiles(List<string> typed, string installer)
    {
        List<string> files = [];
        foreach (var file in typed.Select(Trimmed).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (BadPath(file, "file path") is { } problem)
            {
                return (null, $"{file}: {problem}");
            }

            // they all land in one folder
            var name = System.IO.Path.GetFileName(file);
            if (string.Equals(name, System.IO.Path.GetFileName(installer), StringComparison.OrdinalIgnoreCase))
            {
                return (null, $"{name} has the same name as the installer.");
            }
            files.Add(file);
        }

        return files.Count > MaxFiles ? (null, $"A package can have up to {MaxFiles} additional files.") : (files, null);
    }

    private static (PackageDetection? Detect, string? Problem) CheckDetection(string type, PackageDetection? typed)
    {
        var rule = OneOf(Detections, typed?.Type) ?? (type == DeviceApps.Msi ? "product" : null);
        var value = typed?.Value?.Trim() ?? "";

        switch (rule)
        {
            case null:
                return (null, "Choose a detection rule: how Rabbid Lab checks that it is installed.");

            case "product":
                return ProductCode().IsMatch(value)
                    ? (new PackageDetection(rule, value.ToUpperInvariant()), null)
                    : (null, "Enter the MSI product code, such as {12345678-1234-1234-1234-123456789ABC}.");

            case "file":
                return CheckFileRule(value, Trimmed(typed?.Version));

            case "registry":
                return RegistryKey().IsMatch(value)
                    ? (new PackageDetection(rule, value), null)
                    : (null, "Enter a registry key under HKEY_LOCAL_MACHINE, such as HKLM\\SOFTWARE\\Vendor\\App.");

            default:
                var problem = BadPath(value, "detection script path", ".ps1");
                return problem is null ? (new PackageDetection(rule, value), null) : (null, problem);
        }
    }

    private static (PackageDetection? Detect, string? Problem) CheckFileRule(string path, string? lowestVersion)
    {
        if (path.Length > 260 || !LocalPath().IsMatch(path))
        {
            return (null, "Enter the file to look for, such as C:\\Program Files\\App\\app.exe or %ProgramFiles%\\App\\app.exe.");
        }
        if (lowestVersion is not null && !VersionNumber().IsMatch(lowestVersion))
        {
            return (null, "Enter the minimum version as numbers with dots, such as 24.8 or 1.2.10.6.");
        }
        return (new PackageDetection("file", path, lowestVersion), null);
    }
}
