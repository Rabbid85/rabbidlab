using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace RabbidLab.Server;

/// <summary>A package on the Software page, installed for everyone on a computer, as SYSTEM: a winget package, or an MSI, EXE or PowerShell script on a file share (PackageScripts).</summary>
public sealed class DeviceApp
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Publisher { get; set; }
    public string? About { get; set; }
    public string Category { get; set; } = DeviceApps.Other;

    /// <summary>winget, msi, exe or script. Apps saved before packages had types are winget.</summary>
    public string Type { get; set; } = DeviceApps.Winget;

    /// <summary>The package's ID in the winget repository, such as Microsoft.VisualStudioCode. Empty for the other types.</summary>
    public string Winget { get; set; } = "";

    /// <summary>The version it installs, as the person who added it wrote it or as read from the installer.</summary>
    public string? Version { get; set; }

    /// <summary>The .msi, .exe or .ps1 on a file share (\\server\share\...).</summary>
    public string? Path { get; set; }

    /// <summary>What made an .exe (nsis, inno, ishield, adobe, odt or other), which gives its usual silent switches.</summary>
    public string? Framework { get; set; }

    /// <summary>Silent install switches, or a script's arguments.</summary>
    public string? Switches { get; set; }

    /// <summary>A command line written by hand, run in the folder the installer is copied to, in place of the one built from the path and switches.</summary>
    public string? Command { get; set; }

    public PackageDetection? Detect { get; set; }

    /// <summary>How long installing may run before it's stopped, in minutes.</summary>
    public int? TimeLimit { get; set; }

    /// <summary>Exit codes that count as success.</summary>
    public List<int>? Codes { get; set; }

    /// <summary>required (when the exit code asks for one), never, or always.</summary>
    public string? Restart { get; set; }

    public string? Uninstall { get; set; }
    public List<PackageStep>? Steps { get; set; }

    /// <summary>Files on the share copied next to the installer before it runs: a transform, a settings file, a license.</summary>
    public List<string>? Files { get; set; }

    /// <summary>How its name starts under Installed apps, when that isn't its name here.</summary>
    public string? Shows { get; set; }

    public string? By { get; set; }
    public DateTime Changed { get; set; }

    /// <summary>One Rabbid Lab comes with (BuiltInApps): not kept in apps.json, and not changed or deleted.</summary>
    [JsonIgnore]
    public bool BuiltIn { get; set; }

    /// <summary>A built-in one's name under Installed apps, as a pattern.</summary>
    [JsonIgnore]
    public Regex? Pattern { get; set; }

    /// <summary>VS Code extensions added with it, for each person who uses the computer.</summary>
    [JsonIgnore]
    public IReadOnlyList<VsCodeExtension> Extensions { get; set; } = [];
}

/// <summary>A VS Code extension by its ID (publisher.name), and what people call it.</summary>
public sealed record VsCodeExtension(string Id, string Name);

public sealed class DeviceAppsFile
{
    public List<DeviceApp> Apps { get; set; } = [];
}

/// <summary>How a computer is checked for a package: product (an MSI product code), file (a path, with a lowest version), registry (a key) or script (a .ps1 on a share that writes something and exits 0).</summary>
public sealed record PackageDetection(string Type, string Value, string? Version = null);

/// <summary>A command or PowerShell run before or after the install, in the folder the installer is copied to.</summary>
public sealed record PackageStep(string When, string Type, string Text);

public sealed record AppForm(string? Id, string? Name, string? Winget, string? Publisher = null, string? About = null, string? Category = null, string? Shows = null,
    string? Type = null, string? Version = null, string? Path = null, string? Framework = null, string? Switches = null, string? Command = null, PackageDetection? Detect = null,
    int? TimeLimit = null, List<int>? Codes = null, string? Restart = null, string? Uninstall = null, List<PackageStep>? Steps = null, List<string>? Files = null);

/// <summary>Packages on the Software page (apps.json): built-in winget apps, winget packages added by ID, and MSI, EXE and script packages on a file share. Installing is a normal job (DeviceJobs) with a script the server builds: around a winget ID, so nothing typed runs as code, or from a package's settings (PackageScripts), which only people who can edit scripts may change.</summary>
public sealed partial class DeviceApps(DataFolder folder, TimeProvider clock)
{
    public const string Other = "Other";
    public const string Winget = "winget";
    public const string Msi = "msi";
    public const string Exe = "exe";
    public const string Script = "script";
    public static readonly IReadOnlyList<string> Types = [Winget, Msi, Exe, Script];

    /// <summary>A package's time limit unless set otherwise, in minutes.</summary>
    public const int UsualTimeLimit = 30;
    public static readonly IReadOnlyList<string> Categories = ["Browsers", "Developer tools", "Admin tools", "Utilities", "Office", "Media", "Runtimes", Other];
    public const int MaxApps = 300;
    public const int MaxName = 80;

    /// <summary>How long one app's install may run before it's stopped.</summary>
    public const int Minutes = 45;

    /// <summary>At most this many apps in one job.</summary>
    public const int MostAtOnce = Jobs.MaxSteps;

    // A winget package ID: two to eight parts with dots between, of letters, digits, + - and _.
    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9+_-]{0,31}(\.[A-Za-z0-9+_-]{1,32}){1,7}$")]
    private static partial Regex IdShape();

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private readonly JsonFile<DeviceAppsFile> file = folder.Json<DeviceAppsFile>("apps.json", Json);
    private readonly ConditionalWeakTable<DeviceInventory, Found> found = new();
    private int stamp; // goes up when the apps change, so what was found on each computer is looked for again

    private sealed record Found(int Stamp, Dictionary<string, DeviceProgram> Programs);

    public IReadOnlyList<DeviceApp> All()
    {
        lock (file.Gate)
        {
            return [.. file.Read().Apps, .. BuiltInApps.All];
        }
    }

    public DeviceApp? Find(string? id)
    {
        if (BuiltInApps.Find(id) is { } builtIn)
        {
            return builtIn;
        }
        lock (file.Gate)
        {
            return file.Read().Apps.FirstOrDefault(a => a.Id == id);
        }
    }

    /// <summary>Why it can't be a winget package ID, or null when it can.</summary>
    public static string? BadId(string? winget) =>
        string.IsNullOrWhiteSpace(winget) ? "Enter the package's winget ID, such as Mozilla.Firefox."
        : winget.Trim().Length > 128 || !IdShape().IsMatch(winget.Trim()) ? "Enter a winget ID in the form Publisher.App. Use letters, digits, + - and _, with dots between the parts."
        : null;

    /// <summary>Adds an app, or changes the one with this id.</summary>
    public (DeviceApp? App, string? Problem) Save(AppForm form, string by, string? make = null)
    {
        if (BuiltInApps.Is(form.Id))
        {
            return (null, "Built-in apps cannot be edited.");
        }
        var name = form.Name?.Trim() ?? "";
        if (name.Length is 0 or > MaxName || name.Any(char.IsControl))
        {
            return (null, name.Length == 0 ? "Name is required." : $"Names can be up to {MaxName} characters.");
        }
        var type = Types.FirstOrDefault(t => t == (form.Type ?? Winget).Trim().ToLowerInvariant());
        if (type is null)
        {
            return (null, "Choose the installer type: Windows Installer (MSI), Executable (EXE), PowerShell script or winget package.");
        }
        var winget = "";
        PackageSettings? package = null;
        if (type == Winget)
        {
            if (BadId(form.Winget) is { } bad)
            {
                return (null, bad);
            }
            winget = form.Winget!.Trim();
        }
        else
        {
            (package, var problem) = PackageScripts.Check(type, form);
            if (package is null)
            {
                return (null, problem);
            }
        }
        var category = Categories.FirstOrDefault(c => string.Equals(c, form.Category?.Trim(), StringComparison.OrdinalIgnoreCase)) ?? Other;
        lock (file.Gate)
        {
            var f = file.Read();
            var others = f.Apps.Where(a => a.Id != form.Id).Concat(BuiltInApps.All).ToList();
            if (others.FirstOrDefault(a => string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase)) is not null)
            {
                return (null, $"A package named {name} already exists.");
            }
            if (type == Winget && others.FirstOrDefault(a => a.Type == Winget && string.Equals(a.Winget, winget, StringComparison.OrdinalIgnoreCase)) is { } same)
            {
                return (null, $"{same.Name} already uses the winget ID {same.Winget}.");
            }
            var app = f.Apps.FirstOrDefault(a => a.Id == form.Id);
            if (app is null)
            {
                if (!string.IsNullOrEmpty(form.Id))
                {
                    return (null, "That app no longer exists.");
                }
                if (f.Apps.Count >= MaxApps)
                {
                    return (null, $"You can add up to {MaxApps} custom apps.");
                }
                app = new DeviceApp { Id = make ?? Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant() };
                f.Apps.Add(app);
            }
            (app.Name, app.Type, app.Winget, app.Category) = (name, type, winget, category);
            (app.Publisher, app.About, app.Shows) = (Short(form.Publisher, 80), Short(form.About, 200), Short(form.Shows, 80));
            var p = package;
            (app.Version, app.Path, app.Framework, app.Switches, app.Command, app.Detect) = (p?.Version, p?.Path, p?.Framework, p?.Switches, p?.Command, p?.Detect);
            (app.TimeLimit, app.Codes, app.Restart, app.Uninstall) = (p?.TimeLimit, p?.Codes, p?.Restart, p?.Uninstall);
            (app.Steps, app.Files) = (p is { Steps.Count: > 0 } ? p.Steps : null, p is { Files.Count: > 0 } ? p.Files : null);
            (app.By, app.Changed) = (by, clock.GetUtcNow().UtcDateTime);
            file.Save(f);
            Interlocked.Increment(ref stamp);
            return (app, null);
        }
    }

    public DeviceApp? Delete(string id)
    {
        lock (file.Gate)
        {
            var f = file.Read();
            if (f.Apps.FirstOrDefault(a => a.Id == id) is not { } app)
            {
                return null;
            }
            f.Apps.Remove(app);
            file.Save(f);
            Interlocked.Increment(ref stamp);
            return app;
        }
    }

    /// <summary>Apps a computer has, by app id, from its inventory's software list. Computed once per inventory, and again when the apps change.</summary>
    public IReadOnlyDictionary<string, DeviceProgram> On(DeviceInventory? inventory)
    {
        if (inventory is null)
        {
            return new Dictionary<string, DeviceProgram>();
        }
        var now = Volatile.Read(ref stamp);
        if (found.TryGetValue(inventory, out var known) && known.Stamp == now)
        {
            return known.Programs;
        }
        var apps = All();
        Dictionary<string, DeviceProgram> has = [];
        foreach (var program in inventory.Software ?? [])
        {
            foreach (var app in apps)
            {
                if (!has.ContainsKey(app.Id) && Is(app, program.Name))
                {
                    has[app.Id] = program;
                }
            }
        }
        found.AddOrUpdate(inventory, new Found(now, has));
        return has;
    }

    // Whether a name under Installed apps is this app.
    private static bool Is(DeviceApp app, string name) => app.Pattern is { } pattern ? pattern.IsMatch(name)
        : name.StartsWith(string.IsNullOrWhiteSpace(app.Shows) ? app.Name : app.Shows, StringComparison.OrdinalIgnoreCase);

    private static string? Short(string? text, int most)
    {
        var t = string.Concat((text ?? "").Where(c => !char.IsControl(c))).Trim();
        return t.Length == 0 ? null : t.Length > most ? t[..most] : t;
    }

    private static string Q(string s) => DeviceScripts.Quote(s);

    /// <summary>Several apps by name: all of them when they're few, otherwise how many.</summary>
    public static string Names(IReadOnlyList<DeviceApp> apps) => apps.Count <= 3 ? string.Join(", ", apps.Select(a => a.Name)) : $"{apps.Count} apps";

    /// <summary>An app as a job step: winget installs it machine-wide or upgrades it, then its extras follow. An MSI, EXE or script package runs the script built from its settings.</summary>
    public static JobStep Step(DeviceApp app) => app.Type == Winget
        ? new()
        {
            Title = $"Install {app.Name}", Language = DeviceScripts.PowerShell, Minutes = Minutes,
            Text = DeviceScripts.Clean(Install(app) + (app.Extensions.Count > 0 ? "\n" + AddExtensions(app.Extensions) : "")),
        }
        : new() { Title = $"Install {app.Name}", Language = DeviceScripts.PowerShell, Minutes = TimeLimitOf(app), Text = DeviceScripts.Clean(PackageScripts.Install(app)) };

    /// <summary>How long installing it may run, in minutes.</summary>
    public static int TimeLimitOf(DeviceApp app) => app.Type == Winget ? Minutes : app.TimeLimit ?? UsualTimeLimit;

    // Finds winget where Windows keeps it (SYSTEM has none on PATH) and passes name and ID as quoted strings. Already installed, up to date or restart pending counts as success; anything else fails with winget's exit code. Progress-bar lines are dropped from the output.
    private static string Install(DeviceApp app) => $$"""
        $id = {{Q(app.Winget)}}
        $name = {{Q(app.Name)}}
        $apps = Join-Path $env:ProgramFiles 'WindowsApps'
        $winget = Get-ChildItem (Join-Path $apps 'Microsoft.DesktopAppInstaller_*_*__8wekyb3d8bbwe\winget.exe') -ErrorAction SilentlyContinue |
            Sort-Object { [version]($_.Directory.Name -replace '^Microsoft\.DesktopAppInstaller_([\d.]+)_.*$', '$1') } | Select-Object -Last 1
        if (-not $winget) { 'winget (App Installer) is not on this computer. Windows 10, Windows 11 and Windows Server 2025 come with it.'; exit 1 }
        # Run from there, winget wants the Visual C++ runtime that sits beside it.
        $arch = ($winget.Directory.Name -split '_')[2]
        $runtime = Get-ChildItem (Join-Path $apps "Microsoft.VCLibs.140.00.UWPDesktop_*_${arch}__8wekyb3d8bbwe") -Directory -ErrorAction SilentlyContinue | Sort-Object Name | Select-Object -Last 1
        if ($runtime) { $env:Path = "$($runtime.FullName);$env:Path" }
        "Installing $name ($id) for everyone on this computer."
        $said = & $winget.FullName install --id $id --exact --source winget --scope machine --silent --accept-package-agreements --accept-source-agreements 2>&1
        $code = $LASTEXITCODE
        $said | ForEach-Object { "$_".Trim() } | Where-Object { $_ -match '[A-Za-z]{3}' }
        if ($code -eq 0) { "$name is installed." }
        elseif ($code -eq -1978335189 -or $code -eq -1978335135) { "$name is already installed, and winget has no newer version." }
        elseif ($code -eq -1978334967) { "$name is installed. Windows needs a restart to finish." }
        else {
            $why = switch ($code) {
                -1978335212 { "winget has no package with the ID $id." }
                -1978335216 { 'The package has no installer that installs for every user on this computer.' }
                -1978334975 { "$name is running. Close it, then install again." }
                -1978334974 { 'Another install is running on this computer. Try again in a few minutes.' }
                -1978334966 { 'Windows needs a restart before this can be installed.' }
                -1073741515 { 'winget could not start: the Visual C++ runtime it needs is missing on this computer.' }
                default { '' }
            }
            "winget ended with exit code $code (0x$('{0:X8}' -f $code)). $why".Trim()
            exit 1
        }
        """;

    // VS Code extensions are per user, so SYSTEM can't install them. A scheduled task runs "code --install-extension" as each user: now for whoever is signed in, at sign-in for the rest. Once per user (registry marker), so a removed extension stays removed.
    private static string AddExtensions(IReadOnlyList<VsCodeExtension> extensions) => $$"""
        $cli = Join-Path $env:ProgramFiles 'Microsoft VS Code\bin\code.cmd'
        if (-not (Test-Path $cli)) { "VS Code is not under $env:ProgramFiles, so its extensions were not set up."; exit 1 }
        $extensions = @({{string.Join(", ", extensions.Select(e => Q(e.Id)))}})
        $key = 'HKCU\Software\Rabbid Lab\VS Code extensions'
        $each = foreach ($e in $extensions) { "(reg query `"$key`" /v $e >nul 2>&1 || (call `"$cli`" --install-extension $e >nul 2>&1 && reg add `"$key`" /v $e /d installed /f >nul))" }
        $task = 'Rabbid Lab VS Code extensions'
        try {
            $action = New-ScheduledTaskAction -Execute (Join-Path $env:windir 'System32\conhost.exe') -Argument ('--headless cmd.exe /d /c "' + ($each -join ' & ') + '"')
            $trigger = New-ScheduledTaskTrigger -AtLogOn
            $people = New-ScheduledTaskPrincipal -GroupId 'S-1-5-32-545' -RunLevel Limited
            $settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -MultipleInstances Parallel -ExecutionTimeLimit (New-TimeSpan -Minutes 30)
            Register-ScheduledTask -TaskName $task -Action $action -Trigger $trigger -Principal $people -Settings $settings -Force -ErrorAction Stop | Out-Null
        } catch {
            "The task that adds VS Code extensions for each person could not be made: $($_.Exception.Message.Trim())"
            exit 1
        }
        "Each person who signs in to this computer gets $($extensions -join ', ') in VS Code, once."
        if (Get-Process -Name explorer -ErrorAction SilentlyContinue) {
            Start-ScheduledTask -TaskName $task
            # Whoever is signed in gets it now: up to two minutes for that.
            $until = (Get-Date).AddMinutes(2)
            do { Start-Sleep -Seconds 3 } while ((Get-ScheduledTask -TaskName $task).State -eq 'Running' -and (Get-Date) -lt $until)
            foreach ($e in $extensions) {
                $has = @(Get-Item (Join-Path $env:SystemDrive "Users\*\.vscode\extensions\$e-*") -ErrorAction SilentlyContinue | Where-Object { $_.PSIsContainer } |
                    ForEach-Object { $_.Parent.Parent.Parent.Name } | Sort-Object -Unique)
                if ($has) { "$e is installed for $($has -join ', ')." } else { "$e is not installed for anyone yet. It installs when they sign in." }
            }
        } else { 'Nobody is signed in right now, so it installs when they sign in.' }
        """;
}

/// <summary>Built-in apps: common installs. Each winget ID was verified and has a machine-wide installer (.msi or a setup that installs to Program Files).</summary>
public static class BuiltInApps
{
    public const string Prefix = "builtin-";

    public static bool Is(string? id) => id is not null && id.StartsWith(Prefix, StringComparison.Ordinal);

    private static DeviceApp A(string id, string name, string publisher, string category, string winget, string shows, string about, params VsCodeExtension[] extensions) => new()
    {
        Id = Prefix + id, Name = name, Publisher = publisher, Category = category, Winget = winget, About = about, BuiltIn = true, Extensions = extensions,
        Pattern = new Regex(shows, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled, TimeSpan.FromSeconds(1)),
        Changed = new DateTime(2026, 11, 18, 0, 0, 0, DateTimeKind.Utc),
    };

    public static readonly IReadOnlyList<DeviceApp> All =
    [
        A("chrome", "Google Chrome", "Google", "Browsers", "Google.Chrome", "^Google Chrome$", "Web browser."),
        A("firefox", "Mozilla Firefox", "Mozilla", "Browsers", "Mozilla.Firefox", "^Mozilla Firefox", "Web browser."),
        A("vscode", "Visual Studio Code", "Microsoft", "Developer tools", "Microsoft.VisualStudioCode", "^Microsoft Visual Studio Code$",
            "Code editor. Adds the Claude Code extension for each user of the computer.", new VsCodeExtension("anthropic.claude-code", "Claude Code")),
        A("git", "Git", "The Git Development Community", "Developer tools", "Git.Git", "^Git($| version )", "Version control, with Git Bash."),
        A("github-cli", "GitHub CLI", "GitHub", "Developer tools", "GitHub.cli", "^GitHub CLI", "GitHub from the command line (gh)."),
        A("nodejs", "Node.js LTS", "OpenJS Foundation", "Developer tools", "OpenJS.NodeJS.LTS", @"^Node\.js$", "JavaScript runtime, the long-term support version, with npm."),
        A("notepad-plus-plus", "Notepad++", "Notepad++ Team", "Developer tools", "Notepad++.Notepad++", @"^Notepad\+\+", "Text and code editor."),
        A("winmerge", "WinMerge", "WinMerge", "Developer tools", "WinMerge.WinMerge", "^WinMerge", "Compares and merges files and folders."),
        A("putty", "PuTTY", "Simon Tatham", "Admin tools", "PuTTY.PuTTY", "^PuTTY", "SSH and serial terminal."),
        A("winscp", "WinSCP", "Martin Prikryl", "Admin tools", "WinSCP.WinSCP", "^WinSCP", "Copies files over SFTP, SCP and FTP."),
        A("mremoteng", "mRemoteNG", "Next Generation Software", "Admin tools", "mRemoteNG.mRemoteNG", "^mRemoteNG", "Remote Desktop, SSH and VNC connections in tabs."),
        A("wireshark", "Wireshark", "Wireshark Foundation", "Admin tools", "WiresharkFoundation.Wireshark", "^Wireshark", "Captures and reads network traffic."),
        A("7zip", "7-Zip", "Igor Pavlov", "Utilities", "7zip.7zip", "^7-Zip", "Creates and opens zip, 7z and other archives."),
        A("everything", "Everything", "voidtools", "Utilities", "voidtools.Everything", "^Everything( |$)", "Instant file search by name."),
        A("windirstat", "WinDirStat", "The WinDirStat Team", "Utilities", "WinDirStat.WinDirStat", "^WinDirStat", "Disk usage by folder and file type."),
        A("treesize", "TreeSize Free", "JAM Software", "Utilities", "JAMSoftware.TreeSize.Free", "^TreeSize Free", "Folder sizes on a drive."),
        A("crystaldiskinfo", "CrystalDiskInfo", "Crystal Dew World", "Utilities", "CrystalDewWorld.CrystalDiskInfo", "^CrystalDiskInfo", "Drive health from SMART."),
        A("greenshot", "Greenshot", "Greenshot", "Utilities", "Greenshot.Greenshot", "^Greenshot", "Screenshots with annotations."),
        A("sharex", "ShareX", "ShareX Team", "Utilities", "ShareX.ShareX", "^ShareX", "Screenshots and screen recording."),
        A("keepassxc", "KeePassXC", "KeePassXC Team", "Utilities", "KeePassXCTeam.KeePassXC", "^KeePassXC", "Password manager with a local database file."),
        A("acrobat-reader", "Adobe Acrobat Reader", "Adobe", "Office", "Adobe.Acrobat.Reader.64-bit", "^Adobe Acrobat", "Reads, signs and prints PDF files."),
        A("libreoffice", "LibreOffice", "The Document Foundation", "Office", "TheDocumentFoundation.LibreOffice", "^LibreOffice", "Documents, spreadsheets and slides."),
        A("thunderbird", "Mozilla Thunderbird", "Mozilla", "Office", "Mozilla.Thunderbird", "^Mozilla Thunderbird", "Mail and calendar."),
        A("zoom", "Zoom Workplace", "Zoom", "Office", "Zoom.Zoom", @"^Zoom( Workplace)?( ?\(|$)", "Meetings and chat."),
        A("vlc", "VLC media player", "VideoLAN", "Media", "VideoLAN.VLC", "^VLC media player", "Plays most video and audio files."),
        A("paint-net", "paint.net", "dotPDN", "Media", "dotPDN.PaintDotNet", @"^paint\.net", "Picture and photo editor."),
        A("vcredist-x64", "Visual C++ Redistributable (x64)", "Microsoft", "Runtimes", "Microsoft.VCRedist.2015+.x64", @"^Microsoft Visual C\+\+ (2015-20\d\d|v14) Redistributable \(x64\)",
            "The Visual C++ 2015 to 2022 runtime that many programs need."),
        A("dotnet-desktop-8", ".NET Desktop Runtime 8", "Microsoft", "Runtimes", "Microsoft.DotNet.DesktopRuntime.8", @"^Microsoft Windows Desktop Runtime - 8\.", "Runs Windows apps built on .NET 8."),
    ];

    public static DeviceApp? Find(string? id) => Is(id) ? All.FirstOrDefault(a => a.Id == id) : null;
}
