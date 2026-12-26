using System.Diagnostics;
using System.Runtime.Versioning;
using Microsoft.Win32;
using RabbidLab.Server;

namespace RabbidLab.Tests;

/// <summary>The built-in Windows debloat scripts, run by Windows PowerShell on a practice copy of the registry with stand-ins for the service and task commands: this computer's own Windows is never touched.</summary>
public sealed class DebloatTests : IDisposable
{
    private const string Off = "builtin-debloat";
    private const string Undo = "builtin-debloat-undo";
    private const string Services = @"SYSTEM\CurrentControlSet\Services\";
    private const string Policies = @"SOFTWARE\Policies\Microsoft\";
    private const string Before = @"SOFTWARE\Rabbid Lab\Windows debloat";
    private const string Consolidator = @"\Microsoft\Windows\Customer Experience Improvement Program\Consolidator";
    private const string Proxy = @"\Microsoft\Windows\Autochk\Proxy";

    private readonly string practice = @"Software\RabbidLabTests-" + Guid.NewGuid().ToString("N");
    private readonly string folder = Path.Combine(Path.GetTempPath(), "rabbidlab-debloat-" + Guid.NewGuid().ToString("N"));

    // The service and task commands, on the practice registry: a task is a value under Tasks, 1 when it is on. Sense runs when $sense says so; nothing else does.
    private const string StandIns = """
        $tasks = 'HKLM:\Tasks'
        function Get-Service { param($Name, $ErrorAction) if ($sense -and "$Name" -eq 'Sense') { [pscustomobject]@{ Name = 'Sense'; Status = 'Running' } } }
        function Set-Service { param($Name, $StartupType, $ErrorAction) Set-ItemProperty "$services\$Name" -Name Start -Value @{ Automatic = 2; Manual = 3; Disabled = 4 }[$StartupType] -Type DWord }
        function Start-Service { param($Name, $ErrorAction) "started $Name" }
        function Stop-Service { throw 'nothing runs here' }
        function Get-ScheduledTask { param($TaskPath, $TaskName, $ErrorAction)
            $on = (Get-ItemProperty $tasks -ErrorAction SilentlyContinue)."$TaskPath$TaskName"
            if ($null -ne $on) { [pscustomobject]@{ State = $(if ($on) { 'Ready' } else { 'Disabled' }) } }
        }
        function Enable-ScheduledTask { param($TaskPath, $TaskName, $ErrorAction) Set-ItemProperty $tasks -Name "$TaskPath$TaskName" -Value 1 }
        function Disable-ScheduledTask { param($TaskPath, $TaskName, $ErrorAction) Set-ItemProperty $tasks -Name "$TaskPath$TaskName" -Value 0 }

        """;

    public DebloatTests() => Directory.CreateDirectory(folder);

    public void Dispose()
    {
        if (OperatingSystem.IsWindows())
        {
            Registry.CurrentUser.DeleteSubKeyTree(practice, throwOnMissingSubKey: false);
        }
        try { Directory.Delete(folder, recursive: true); } catch (IOException) { } // the virus scanner can still be reading a script
    }

    [Fact]
    public async Task Turns_off_what_is_on_and_undo_puts_each_back_as_it_was()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }
        Set(Services + "BcastDVRUserService", ("Start", 3), ("Type", 0x60));
        Set(Services + "BcastDVRUserService_1a2b", ("Start", 3), ("Type", 0xE0));
        Set(Services + "DiagTrack", ("Start", 2), ("Type", 0x10));
        Set(Services + "WSAIFabricSvc", ("Start", 2), ("Type", 0x20));
        Set(Services + "MapsBroker", ("Start", 4), ("Type", 0x10)); // off before: undo leaves it off
        Set("Tasks", (Consolidator, 1), (Proxy, 0)); // Proxy was off before
        Set(Policies + "Edge", ("BackgroundModeEnabled", 1)); // someone set this one: undo puts it back

        var off = await Run(Off);
        int?[] offServices = [Start("BcastDVRUserService"), Start("BcastDVRUserService_1a2b"), Start("DiagTrack"), Start("WSAIFabricSvc"), Start("MapsBroker")];
        object?[] offPolicies = [Policy(@"Windows\GameDVR", "AllowGameDVR"), Policy("Edge", "StartupBoostEnabled"), Policy("Edge", "BackgroundModeEnabled"),
            Policy(@"Windows\DeliveryOptimization", "DODownloadMode"), Policy(@"Windows\AdvertisingInfo", "DisabledByGroupPolicy")];
        object?[] offTasks = [Get("Tasks", Consolidator), Get("Tasks", Proxy)];
        var again = await Run(Off); // a second run keeps what the first one saved
        var undo = await Run(Undo);

        Assert.Equal(0, off.Exit);
        Assert.Equal([4, 4, 4, 3, 4], offServices);
        Assert.Equal([0, 0, 0, 0, 1], offPolicies);
        Assert.Equal([0, 0], offTasks);
        Assert.Contains("Diagnostic data sent to Microsoft: turned off.", off.Said);
        Assert.Contains("Offline maps: already off.", off.Said);
        Assert.Contains("Store demo mode: not on this computer.", off.Said);
        Assert.DoesNotContain(": turned off", again.Said);
        Assert.Equal(0, undo.Exit);
        Assert.Equal([3, 3, 2, 2, 4], [Start("BcastDVRUserService"), Start("BcastDVRUserService_1a2b"), Start("DiagTrack"), Start("WSAIFabricSvc"), Start("MapsBroker")]);
        Assert.Equal([null, null, 1, null, null], [Policy(@"Windows\GameDVR", "AllowGameDVR"), Policy("Edge", "StartupBoostEnabled"), Policy("Edge", "BackgroundModeEnabled"),
            Policy(@"Windows\DeliveryOptimization", "DODownloadMode"), Policy(@"Windows\AdvertisingInfo", "DisabledByGroupPolicy")]);
        Assert.Equal([1, 0], [Get("Tasks", Consolidator), Get("Tasks", Proxy)]);
        Assert.Contains("started DiagTrack", undo.Said);
        Assert.DoesNotContain("started BcastDVRUserService", undo.Said);
        using var left = Registry.CurrentUser.OpenSubKey($@"{practice}\{Before}");
        Assert.Null(left);
        Assert.Contains("Nothing to undo", (await Run(Undo)).Said);
    }

    [Fact]
    public async Task Turns_off_only_what_is_selected()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }
        Set(Services + "DiagTrack", ("Start", 2), ("Type", 0x10));
        Set(Services + "MapsBroker", ("Start", 2), ("Type", 0x10));

        var off = await Run(Off, extras: ["Offline maps"]);

        Assert.Equal("Offline maps: turned off.", off.Said.Trim());
        Assert.Equal([2, 4], [Start("DiagTrack"), Start("MapsBroker")]);
        Assert.Null(Policy("Edge", "StartupBoostEnabled"));
    }

    [Fact]
    public async Task Everything_that_can_be_selected_is_in_the_script()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }
        var extras = Assert.Single(BuiltInScripts.Find(Off)!.Options);

        var off = await Run(Off);

        Assert.Equal(extras.Choices, off.Said.Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Select(line => line[..line.IndexOf(':')]));
        Assert.Equal(extras.Choices, extras.Value);
    }

    [Theory]
    [InlineData(true, false, "Defender for Endpoint uses it")]
    [InlineData(false, true, "Intune reports use it")]
    public async Task Diagnostic_data_stays_on_where_something_uses_it(bool sense, bool intune, string why)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }
        Set(Services + "DiagTrack", ("Start", 2), ("Type", 0x10));
        Set("Tasks", (Consolidator, 1));
        if (intune)
        {
            Set(@"SOFTWARE\Microsoft\Enrollments\1", ("ProviderID", "MS DM Server"));
        }

        var off = await Run(Off, sense);

        Assert.Equal(0, off.Exit);
        Assert.Contains($"left on. {why}.", off.Said);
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
        Set(Services + "WSAIFabricSvc", ("Start", 4), ("Type", 0x20));

        var off = await Run(Off);
        await Run(Undo);

        Assert.Contains("Windows AI service: already off.", off.Said);
        Assert.Equal(4, Start("WSAIFabricSvc"));
    }

    [SupportedOSPlatform("windows")]
    private void Set(string key, params (string Name, object Value)[] values)
    {
        using var at = Registry.CurrentUser.CreateSubKey($@"{practice}\{key}");
        foreach (var (name, value) in values)
        {
            at.SetValue(name, value);
        }
    }

    [SupportedOSPlatform("windows")]
    private object? Get(string key, string name)
    {
        using var at = Registry.CurrentUser.OpenSubKey($@"{practice}\{key}");
        return at?.GetValue(name);
    }

    [SupportedOSPlatform("windows")]
    private int? Start(string service) => (int?)Get(Services + service, "Start");

    [SupportedOSPlatform("windows")]
    private object? Policy(string key, string name) => Get(Policies + key, name);

    private async Task<(int Exit, string Said)> Run(string id, bool sense = false, string[]? extras = null)
    {
        var text = ScriptOptions.TextOf(BuiltInScripts.Find(id)!, extras is null ? null : new() { ["extras"] = [.. extras] });
        var script = (StandIns + text).Replace(@"HKLM:\", $@"HKCU:\{practice}\");
        Assert.DoesNotContain("HKLM", script);
        var file = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".ps1");
        await File.WriteAllTextAsync(file, $"$sense = ${(sense ? "true" : "false")}\r\n{script}");
        using var p = Process.Start(new ProcessStartInfo("powershell.exe", $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"{file}\"")
        {
            RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true,
        })!;
        var errors = p.StandardError.ReadToEndAsync();
        var said = await p.StandardOutput.ReadToEndAsync();
        await p.WaitForExitAsync();
        Assert.Equal("", (await errors).Trim());
        return (p.ExitCode, said);
    }
}
