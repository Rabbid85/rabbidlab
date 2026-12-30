using System.Diagnostics;
using System.Runtime.Versioning;
using Microsoft.Win32;
using RabbidLab.Server;

namespace RabbidLab.Tests;

/// <summary>the Windows debloat scripts on a practice copy of the registry. nothing here touches this computer's own Windows</summary>
public sealed class DebloatTests : IDisposable
{
    private const string Debloat = "builtin-debloat";
    private const string Undo = "builtin-debloat-undo";
    private const string Services = @"SYSTEM\CurrentControlSet\Services\";
    private const string Policies = @"SOFTWARE\Policies\Microsoft\";
    private const string SavedState = @"SOFTWARE\Rabbid Lab\Windows debloat";
    private const string Consolidator = @"\Microsoft\Windows\Customer Experience Improvement Program\Consolidator";
    private const string Proxy = @"\Microsoft\Windows\Autochk\Proxy";

    private readonly string practice = @"Software\RabbidLabTests-" + Guid.NewGuid().ToString("N");
    private readonly string folder = Path.Combine(Path.GetTempPath(), "rabbidlab-debloat-" + Guid.NewGuid().ToString("N"));

    // a task is a value under Tasks, 1 when it's on. Sense runs when $sense says so, nothing else does
    private const string StandIns = """
        $tasks = 'HKLM:\Tasks'
        function Get-Service { param($Name, $ErrorAction)
            if ($sense -and "$Name" -eq 'Sense') { [pscustomobject]@{ Name = 'Sense'; Status = 'Running' } }
        }
        function Set-Service { param($Name, $StartupType, $ErrorAction)
            $start = @{ Automatic = 2; Manual = 3; Disabled = 4 }[$StartupType]
            Set-ItemProperty "$services\$Name" -Name Start -Value $start -Type DWord
        }
        function Start-Service { param($Name, $ErrorAction) "started $Name" }
        function Stop-Service { throw 'nothing runs here' }
        function Get-ScheduledTask { param($TaskPath, $TaskName, $ErrorAction)
            $on = (Get-ItemProperty $tasks -ErrorAction SilentlyContinue)."$TaskPath$TaskName"
            if ($null -ne $on) { [pscustomobject]@{ State = $(if ($on) { 'Ready' } else { 'Disabled' }) } }
        }
        function Enable-ScheduledTask { param($TaskPath, $TaskName, $ErrorAction)
            Set-ItemProperty $tasks -Name "$TaskPath$TaskName" -Value 1
        }
        function Disable-ScheduledTask { param($TaskPath, $TaskName, $ErrorAction)
            Set-ItemProperty $tasks -Name "$TaskPath$TaskName" -Value 0
        }

        """;

    public DebloatTests() => Directory.CreateDirectory(folder);

    public void Dispose()
    {
        if (OperatingSystem.IsWindows())
        {
            Registry.CurrentUser.DeleteSubKeyTree(practice, throwOnMissingSubKey: false);
        }

        try
        {
            Directory.Delete(folder, recursive: true);
        }
        catch (IOException)
        {
            // the virus scanner can still be reading a script
        }
    }

    [Fact]
    public async Task Turns_off_what_is_on_and_undo_puts_each_back_as_it_was()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        string[] services = ["BcastDVRUserService", "BcastDVRUserService_1a2b", "DiagTrack", "WSAIFabricSvc", "MapsBroker"];
        SetService("BcastDVRUserService", start: 3, type: 0x60);
        SetService("BcastDVRUserService_1a2b", start: 3, type: 0xE0);
        SetService("DiagTrack", start: 2, type: 0x10);
        SetService("WSAIFabricSvc", start: 2, type: 0x20);

        // these two were off before, undo leaves them off
        SetService("MapsBroker", start: 4, type: 0x10);
        Set("Tasks", (Consolidator, 1), (Proxy, 0));

        // somebody's own setting, undo puts it back
        Set(Policies + "Edge", ("BackgroundModeEnabled", 1));

        var off = await Run(Debloat);

        Assert.Equal(0, off.Exit);
        Assert.Equal([4, 4, 4, 3, 4], services.Select(Start));
        Assert.Equal([0, 0, 0, 0, 1], PoliciesNow());
        Assert.Equal([0, 0], TasksNow());
        Assert.Contains("Diagnostic data sent to Microsoft: turned off.", off.Output);
        Assert.Contains("Offline maps: already off.", off.Output);
        Assert.Contains("Store demo mode: not on this computer.", off.Output);

        // a second run keeps what the first one saved
        var again = await Run(Debloat);
        Assert.DoesNotContain(": turned off", again.Output);

        var undo = await Run(Undo);

        Assert.Equal(0, undo.Exit);
        Assert.Equal([3, 3, 2, 2, 4], services.Select(Start));
        Assert.Equal([null, null, 1, null, null], PoliciesNow());
        Assert.Equal([1, 0], TasksNow());
        Assert.Contains("started DiagTrack", undo.Output);
        Assert.DoesNotContain("started BcastDVRUserService", undo.Output);

        using var saved = Registry.CurrentUser.OpenSubKey($@"{practice}\{SavedState}");
        Assert.Null(saved);
        Assert.Contains("Nothing to undo", (await Run(Undo)).Output);
    }

    [Fact]
    public async Task Turns_off_only_what_is_selected()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        SetService("DiagTrack", start: 2, type: 0x10);
        SetService("MapsBroker", start: 2, type: 0x10);

        var off = await Run(Debloat, extras: ["Offline maps"]);

        Assert.Equal("Offline maps: turned off.", off.Output.Trim());
        Assert.Equal(2, Start("DiagTrack"));
        Assert.Equal(4, Start("MapsBroker"));
        Assert.Null(Policy("Edge", "StartupBoostEnabled"));
    }

    [Fact]
    public async Task Everything_that_can_be_selected_is_in_the_script()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var extras = Assert.Single(BuiltInScripts.Find(Debloat)!.Options);

        var off = await Run(Debloat);

        var lines = off.Output.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(extras.Choices, lines.Select(line => line[..line.IndexOf(':')]));
        Assert.Equal(extras.Choices, extras.Value);
    }

    [Theory]
    [InlineData(true, false, "Defender for Endpoint uses it")]
    [InlineData(false, true, "Intune reports use it")]
    public async Task Diagnostic_data_stays_on_where_something_uses_it(bool hasSense, bool hasIntune, string why)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        SetService("DiagTrack", start: 2, type: 0x10);
        Set("Tasks", (Consolidator, 1));
        if (hasIntune)
        {
            Set(@"SOFTWARE\Microsoft\Enrollments\1", ("ProviderID", "MS DM Server"));
        }

        var off = await Run(Debloat, hasSense);

        Assert.Equal(0, off.Exit);
        Assert.Contains($"left on. {why}.", off.Output);
        Assert.Equal(2, Start("DiagTrack"));
        Assert.Equal(1, Get("Tasks", Consolidator));
    }

    [Fact]
    public async Task A_service_someone_disabled_is_not_turned_up_to_manual()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        SetService("WSAIFabricSvc", start: 4, type: 0x20);

        var off = await Run(Debloat);
        await Run(Undo);

        Assert.Contains("Windows AI service: already off.", off.Output);
        Assert.Equal(4, Start("WSAIFabricSvc"));
    }

    // --- the practice registry ---
    [SupportedOSPlatform("windows")]
    private void Set(string key, params (string Name, object Value)[] values)
    {
        using var opened = Registry.CurrentUser.CreateSubKey($@"{practice}\{key}");
        foreach (var (name, value) in values)
        {
            opened.SetValue(name, value);
        }
    }

    [SupportedOSPlatform("windows")]
    private void SetService(string service, int start, int type) => Set(Services + service, ("Start", start), ("Type", type));

    [SupportedOSPlatform("windows")]
    private object? Get(string key, string name)
    {
        using var opened = Registry.CurrentUser.OpenSubKey($@"{practice}\{key}");
        return opened?.GetValue(name);
    }

    [SupportedOSPlatform("windows")]
    private int? Start(string service) => (int?)Get(Services + service, "Start");

    [SupportedOSPlatform("windows")]
    private object? Policy(string key, string name) => Get(Policies + key, name);

    [SupportedOSPlatform("windows")]
    private object?[] PoliciesNow() =>
    [
        Policy(@"Windows\GameDVR", "AllowGameDVR"),
        Policy("Edge", "StartupBoostEnabled"),
        Policy("Edge", "BackgroundModeEnabled"),
        Policy(@"Windows\DeliveryOptimization", "DODownloadMode"),
        Policy(@"Windows\AdvertisingInfo", "DisabledByGroupPolicy"),
    ];

    [SupportedOSPlatform("windows")]
    private object?[] TasksNow() => [Get("Tasks", Consolidator), Get("Tasks", Proxy)];

    private async Task<(int Exit, string Output)> Run(string id, bool hasSense = false, string[]? extras = null)
    {
        var chosen = extras is null ? null : new Dictionary<string, List<string>> { ["extras"] = [.. extras] };
        var text = ScriptOptions.TextOf(BuiltInScripts.Find(id)!, chosen);
        var script = (StandIns + text).Replace(@"HKLM:\", $@"HKCU:\{practice}\");
        Assert.DoesNotContain("HKLM", script);

        var file = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".ps1");
        await File.WriteAllTextAsync(file, $"$sense = ${(hasSense ? "true" : "false")}\r\n{script}");

        var start = new ProcessStartInfo("powershell.exe", $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"{file}\"")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        using var powershell = Process.Start(start)!;
        var errors = powershell.StandardError.ReadToEndAsync();
        var output = await powershell.StandardOutput.ReadToEndAsync();
        await powershell.WaitForExitAsync();
        Assert.Equal("", (await errors).Trim());

        return (powershell.ExitCode, output);
    }
}
