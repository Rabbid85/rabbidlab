<#
.SYNOPSIS
Takes the Rabbid Lab client off a computer when its server is gone.

.DESCRIPTION
The client can only be uninstalled when its Rabbid Lab server allows it (Devices, Uninstall now) or with the
computer's uninstall code. If the server was removed first, nothing can allow it any more. This script clears the
lock and uninstalls the client. If the client had blocked the computer's network (Devices, Block network) or programs
(watched programs), those are unblocked too, also on a computer whose client is already gone. It needs administrator
rights on the computer, and it leaves a line in the computer's Application event log.

If the server still exists, use Uninstall now in Devices instead.

Three ways to run it:
  - On the computer itself, in PowerShell started as administrator, with no parameters.
  - From one computer for many, with -ComputerName (PowerShell remoting has to be on there).
  - As a Group Policy startup script, which also gets computers that are off now, the next time they start.
    A computer without the client is left alone, so the policy can be linked to all of them.

If Rabbid Lab's own "Rabbid Lab Client" policy is still in Group Policy Management, delete it first. It installs the
client again on every computer that doesn't have it.

.PARAMETER ComputerName
Computers to do it on from here. The ones that don't answer are listed as Not reached.

.PARAMETER Check
Changes nothing. Only says whether the client is installed, whether it's locked and which server it points at.

.PARAMETER Report
A folder that gets one small text file per computer saying how it went, such as a share computers can write to.
For the startup script, to see which computers are done. Not used with -ComputerName, which lists the results itself.

.EXAMPLE
.\Remove-RabbidLabClient.ps1

.EXAMPLE
.\Remove-RabbidLabClient.ps1 -ComputerName (Get-Content .\computers.txt)

.EXAMPLE
.\Remove-RabbidLabClient.ps1 -ComputerName PC01, PC02 -Check
#>
[CmdletBinding()]
param(
    [string[]] $ComputerName,
    [switch] $Check,
    [string] $Report
)

# everything that happens on one computer. -ComputerName sends it to the others as it is, so nothing in here can use the rest of the file
$work = {
    param([bool] $Check, [string] $Report)
    $ErrorActionPreference = 'Stop'
    $keyPath = 'SOFTWARE\Rabbid Lab\Client'
    $data = Join-Path $env:ProgramData 'Rabbid Lab Client'
    $blockedList = Join-Path $data 'Service\watch-blocked.json'
    $out = [pscustomobject] @{ Computer = $env:COMPUTERNAME; Result = ''; Server = ''; Detail = '' }

    # the client writes to the 64-bit registry, this can be a 32-bit PowerShell
    function Open-Registry {
        [Microsoft.Win32.RegistryKey]::OpenBaseKey(
            [Microsoft.Win32.RegistryHive]::LocalMachine,
            [Microsoft.Win32.RegistryView]::Registry64)
    }

    # its id in the list of installed programs, nothing when it isn't there
    function Find-Product($hklm) {
        $found = $null
        $list = $hklm.OpenSubKey('SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall')
        foreach ($name in $list.GetSubKeyNames()) {
            if ($name -notlike '{*') {
                continue
            }
            $entry = $list.OpenSubKey($name)
            if ($entry.GetValue('DisplayName') -eq 'Rabbid Lab Client' -and $entry.GetValue('WindowsInstaller') -eq 1) {
                $found = $name
            }
            $entry.Close()
        }
        $list.Close()
        $found
    }

    function Assert-Administrator($me) {
        if (-not ([Security.Principal.WindowsPrincipal] $me).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
            throw 'This needs administrator rights. Start PowerShell with Run as administrator.'
        }
    }

    function Add-NativeCalls {
        if ('RabbidLabNet' -as [type]) {
            return
        }
        Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

public static class RabbidLabNet
{
    private const uint AuthnWindows = 10;

    [DllImport("fwpuclnt.dll")]
    private static extern uint FwpmEngineOpen0(IntPtr server, uint authn, IntPtr identity, IntPtr session, out IntPtr engine);

    [DllImport("fwpuclnt.dll")]
    private static extern uint FwpmEngineClose0(IntPtr engine);

    [DllImport("fwpuclnt.dll")]
    private static extern uint FwpmFilterDeleteByKey0(IntPtr engine, ref Guid key);

    [DllImport("fwpuclnt.dll")]
    private static extern uint FwpmSubLayerDeleteByKey0(IntPtr engine, ref Guid key);

    [DllImport("fwpuclnt.dll")]
    private static extern uint FwpmProviderDeleteByKey0(IntPtr engine, ref Guid key);

    // the same keys as in the client's NetworkFilter.cs. How many were there, -1 when Windows won't let us look
    public static int Clear()
    {
        IntPtr engine;
        if (FwpmEngineOpen0(IntPtr.Zero, AuthnWindows, IntPtr.Zero, IntPtr.Zero, out engine) != 0)
        {
            return -1;
        }
        try
        {
            var removed = 0;
            for (var number = 0; number < 64; number++)
            {
                var rule = new Guid(0xb0b2a6f4, 0x52c1, 0x4d0e, 0x9c, 0x7e, 0x5a, 0x1f, 0x3c, 0x8d, 0x7f, (byte) number);
                if (FwpmFilterDeleteByKey0(engine, ref rule) == 0)
                {
                    removed++;
                }
            }
            var layer = new Guid("b0b2a6f4-52c1-4d0e-9c7e-5a1f3c8d7e11");
            if (FwpmSubLayerDeleteByKey0(engine, ref layer) == 0)
            {
                removed++;
            }
            var owner = new Guid("b0b2a6f4-52c1-4d0e-9c7e-5a1f3c8d7e10");
            FwpmProviderDeleteByKey0(engine, ref owner);
            return removed;
        }
        finally
        {
            FwpmEngineClose0(engine);
        }
    }

    private const uint AdjustAndQuery = 0x28;
    private const int Enabled = 2;
    private const uint Connect = 1;
    private const uint ChangeOwner = 0x00080000;
    private const uint ChangePermissions = 0x00040000;
    private const uint OwnerPart = 1;
    private const uint PermissionsPart = 4;

    // what Windows gives any new service
    private const string UsualPermissions =
        "D:(A;;CCLCSWRPWPDTLOCRRC;;;SY)(A;;CCDCLCSWRPWPDTLOCRSDRCWDWO;;;BA)(A;;CCLCSWLOCRRC;;;IU)(A;;CCLCSWLOCRRC;;;SU)";

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct Privilege
    {
        public int Count;
        public long Luid;
        public int Attributes;
    }

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool LookupPrivilegeValue(string system, string name, out long luid);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool AdjustTokenPrivileges(
        IntPtr token, bool disableAll, ref Privilege state, int length, IntPtr previous, IntPtr returned);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr OpenSCManager(string machine, string database, uint access);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr OpenService(IntPtr manager, string name, uint access);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool SetServiceObjectSecurity(IntPtr service, uint information, byte[] descriptor);

    [DllImport("advapi32.dll")]
    private static extern bool CloseServiceHandle(IntPtr handle);

    // on a locked computer administrators can't stop the client. They may always take ownership though, and then change that
    public static bool Usual(string name)
    {
        AllowTakingOwnership();
        var manager = OpenSCManager(null, null, Connect);
        if (manager == IntPtr.Zero)
        {
            return false;
        }
        try
        {
            Set(manager, name, ChangeOwner, OwnerPart, "O:BA");
            return Set(manager, name, ChangePermissions, PermissionsPart, UsualPermissions);
        }
        finally
        {
            CloseServiceHandle(manager);
        }
    }

    private static void AllowTakingOwnership()
    {
        IntPtr token;
        long luid;
        if (OpenProcessToken(GetCurrentProcess(), AdjustAndQuery, out token)
            && LookupPrivilegeValue(null, "SeTakeOwnershipPrivilege", out luid))
        {
            var take = new Privilege { Count = 1, Luid = luid, Attributes = Enabled };
            AdjustTokenPrivileges(token, false, ref take, 0, IntPtr.Zero, IntPtr.Zero);
        }
    }

    private static bool Set(IntPtr manager, string name, uint access, uint part, string permissions)
    {
        var service = OpenService(manager, name, access);
        if (service == IntPtr.Zero)
        {
            return false;
        }
        try
        {
            var descriptor = new RawSecurityDescriptor(permissions);
            var bytes = new byte[descriptor.BinaryLength];
            descriptor.GetBinaryForm(bytes, 0);
            return SetServiceObjectSecurity(service, part, bytes);
        }
        finally
        {
            CloseServiceHandle(service);
        }
    }
}

public static class RabbidLabFile
{
    private const uint ReadPermissions = 0x00020000;
    private const uint ChangePermissions = 0x00040000;
    private const uint ShareEverything = 7;
    private const uint OpenExisting = 3;
    private const uint DontFollowLinks = 0x00200000;
    private const int FileObject = 1;
    private const uint PermissionsPart = 4;
    private const int StartProgram = 0x20;

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern SafeFileHandle CreateFile(
        string path, uint access, uint share, IntPtr security, uint mode, uint flags, IntPtr template);

    [DllImport("advapi32.dll")]
    private static extern int GetSecurityInfo(
        SafeFileHandle file, int kind, uint parts, IntPtr owner, IntPtr group, out IntPtr rules, IntPtr audit, out IntPtr descriptor);

    [DllImport("advapi32.dll")]
    private static extern int SetSecurityInfo(
        SafeFileHandle file, int kind, uint parts, IntPtr owner, IntPtr group, byte[] rules, IntPtr audit);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);

    // takes away the one rule in the client's FileBlock.cs. One handle for all of it, so the file can't be swapped in between
    public static bool Unblock(string path)
    {
        using (var file = CreateFile(
            path, ReadPermissions | ChangePermissions, ShareEverything, IntPtr.Zero, OpenExisting, DontFollowLinks, IntPtr.Zero))
        {
            if (file.IsInvalid)
            {
                return false;
            }
            IntPtr rules;
            IntPtr descriptor;
            if (GetSecurityInfo(file, FileObject, PermissionsPart, IntPtr.Zero, IntPtr.Zero, out rules, IntPtr.Zero, out descriptor) != 0)
            {
                return false;
            }
            try
            {
                return rules == IntPtr.Zero || Clear(file, rules);
            }
            finally
            {
                LocalFree(descriptor);
            }
        }
    }

    private static bool Clear(SafeFileHandle file, IntPtr rules)
    {
        const int sizeAt = 2;
        var bytes = new byte[(ushort) Marshal.ReadInt16(rules, sizeAt)];
        Marshal.Copy(rules, bytes, 0, bytes.Length);
        var list = new RawAcl(bytes, 0);
        var before = list.Count;
        for (var i = list.Count - 1; i >= 0; i--)
        {
            if (IsOurs(list[i] as CommonAce))
            {
                list.RemoveAce(i);
            }
        }
        if (list.Count == before)
        {
            return true;
        }

        bytes = new byte[list.BinaryLength];
        list.GetBinaryForm(bytes, 0);
        return SetSecurityInfo(file, FileObject, PermissionsPart, IntPtr.Zero, IntPtr.Zero, bytes, IntPtr.Zero) == 0;
    }

    private static bool IsOurs(CommonAce rule)
    {
        return rule != null
            && rule.AceQualifier == AceQualifier.AccessDenied
            && rule.AceFlags == AceFlags.None
            && rule.AccessMask == StartProgram
            && rule.SecurityIdentifier.IsWellKnown(WellKnownSidType.WorldSid);
    }
}
'@
    }

    # Block network in Devices stays in Windows when the client is gone. True when there was one
    function Clear-NetworkBlock {
        try {
            [RabbidLabNet]::Clear() -gt 0
        }
        catch {
            $false
        }
    }

    # the client wrote down which programs it blocked. Gives back how many can start again and the ones that still can't
    function Clear-ProgramBlocks {
        $done = @{ Unblocked = 0; Left = @() }
        if (-not (Test-Path -LiteralPath $blockedList)) {
            return $done
        }
        try {
            $files = Get-Content -LiteralPath $blockedList -Raw -Encoding UTF8 | ConvertFrom-Json
        }
        catch {
            $done.Left = @('the list of them could not be read')
            return $done
        }
        foreach ($path in $files | ForEach-Object { $_.path } | Sort-Object -Unique) {
            if (-not (Test-Path -LiteralPath $path)) {
                continue
            }
            $isOpen = $false
            try {
                $isOpen = [RabbidLabFile]::Unblock($path)
            }
            catch { }
            if ($isOpen) {
                $done.Unblocked++
            }
            else {
                $done.Left += $path
            }
        }
        $done
    }

    function Get-BlockWords($blocks) {
        if ($blocks.Unblocked -eq 1) {
            '1 program was blocked and can start again'
        }
        elseif ($blocks.Unblocked) {
            "$($blocks.Unblocked) programs were blocked and can start again"
        }
        if ($blocks.Left) {
            "Still blocked: $($blocks.Left -join ', '). The list stays in $blockedList, run this again"
        }
    }

    # an update that isn't confirmed yet leaves a task that puts the client from before it back
    function Remove-RollbackTask {
        try {
            Unregister-ScheduledTask -TaskName 'Rabbid Lab Client Rollback' -TaskPath '\' -Confirm:$false -ErrorAction Stop
        }
        catch { }
    }

    # the main service locks the uninstall again every minute, and the guard starts it again
    function Stop-Client {
        $guard = 'RabbidLabClientGuard'
        $client = 'RabbidLabClient'
        foreach ($name in $guard, $client) {
            try {
                [void] [RabbidLabNet]::Usual($name)
            }
            catch { }
        }

        $wait = [TimeSpan]::FromSeconds(30)
        $service = Get-Service $guard -ErrorAction SilentlyContinue
        if ($service -and $service.Status -ne 'Stopped') {
            Stop-Service -InputObject $service -Force
            $service.WaitForStatus('Stopped', $wait)
        }

        $service = Get-Service $client -ErrorAction SilentlyContinue
        if ($service -and $service.Status -eq 'StartPending') {
            try {
                $service.WaitForStatus('Running', $wait)
            }
            catch { }
            $service.Refresh()
        }
        if ($service -and $service.Status -ne 'Stopped') {
            Stop-Service -InputObject $service -Force
            $service.WaitForStatus('Stopped', $wait)
        }

        # the tray icons have the exe open too
        Get-Process RabbidLab-Client, RabbidLab-Client-Guard -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    }

    # the MSI looks for RemovalAllowed, the rest is what could lock it again
    function Clear-Lock($hklm) {
        $key = $hklm.CreateSubKey($keyPath)
        foreach ($name in 'LastContact', 'UninstallCode', 'UnlockAfterDays', 'CodeUnlockedUntil', 'CodeUsed', 'RemovalUntil') {
            $key.DeleteValue($name, $false)
        }
        $key.SetValue('RemovalAllowed', 'yes', [Microsoft.Win32.RegistryValueKind]::String)
        $key.Close()
        Remove-Item (Join-Path $data 'identity.dat') -Force -ErrorAction SilentlyContinue
    }

    # true when Windows wants a restart
    function Uninstall-Client([string] $product) {
        $restartNeeded = 3010
        $alreadyGone = 1605
        $msiexec = Join-Path $env:SystemRoot 'System32\msiexec.exe'
        $msi = Start-Process $msiexec -ArgumentList "/x $product /qn /norestart" -Wait -PassThru
        if ($msi.ExitCode -notin 0, $restartNeeded, $alreadyGone) {
            throw "Windows Installer returned $($msi.ExitCode). The client is unlocked now: uninstall it from Installed apps."
        }
        $msi.ExitCode -eq $restartNeeded
    }

    function Write-Event([string] $text) {
        $source = 'Rabbid Lab Client'
        try {
            if (-not [Diagnostics.EventLog]::SourceExists($source)) {
                [Diagnostics.EventLog]::CreateEventSource($source, 'Application')
            }
            [Diagnostics.EventLog]::WriteEntry($source, $text, 'Warning', 4101)
        }
        catch { }
    }

    # the client from before the last update, Windows Installer doesn't know about it
    function Remove-PreviousClient {
        $programs = $env:ProgramW6432
        if (-not $programs) {
            $programs = $env:ProgramFiles
        }
        $folder = Join-Path $programs 'Rabbid Lab Client'
        foreach ($name in 'Previous', 'Previous.new') {
            Remove-Item (Join-Path $folder $name) -Recurse -Force -ErrorAction SilentlyContinue
        }
        if ((Test-Path $folder) -and -not (Get-ChildItem $folder -Force)) {
            Remove-Item $folder -Force -ErrorAction SilentlyContinue
        }
    }

    # the installer keeps these for the next time, and they name the server that's gone
    function Remove-Leftovers($hklm, [bool] $keepsList) {
        $hklm.DeleteSubKeyTree($keyPath, $false)
        $vendor = $hklm.OpenSubKey('SOFTWARE\Rabbid Lab')
        if ($vendor) {
            $isEmpty = $vendor.SubKeyCount -eq 0 -and $vendor.ValueCount -eq 0
            $vendor.Close()
            if ($isEmpty) {
                $hklm.DeleteSubKey('SOFTWARE\Rabbid Lab', $false)
            }
        }
        if (-not $keepsList) {
            Remove-Item $data -Recurse -Force -ErrorAction SilentlyContinue
        }
    }

    # a computer that never had the client must not write over what an earlier run said
    function Write-Report {
        try {
            $file = Join-Path $Report "$env:COMPUTERNAME.txt"
            if ($out.Result -ne 'Not installed' -or -not (Test-Path $file)) {
                "$(Get-Date -Format s)`t$($out.Result)`t$($out.Detail)" | Set-Content $file -Encoding UTF8
            }
        }
        catch { }
    }

    try {
        $hklm = Open-Registry
        $product = Find-Product $hklm
        $isLocked = $false
        $key = $hklm.OpenSubKey($keyPath)
        if ($key) {
            $out.Server = [string] $key.GetValue('Server')
            $isLocked = $key.GetValue('RemovalAllowed') -ne 'yes'
            $key.Close()
        }

        if ($Check) {
            if (-not $product) {
                $out.Result = 'Not installed'
            }
            elseif ($isLocked) {
                $out.Result = 'Installed, locked'
            }
            else {
                $out.Result = 'Installed, not locked'
            }
            return $out
        }

        $me = [Security.Principal.WindowsIdentity]::GetCurrent()
        Assert-Administrator $me
        try {
            Add-NativeCalls
        }
        catch { }

        Remove-RollbackTask
        if ($product) {
            Stop-Client
            $wasBlocked = Clear-NetworkBlock
            $blocks = Clear-ProgramBlocks
            Clear-Lock $hklm
            $details = @()
            if (Uninstall-Client $product) {
                $details += 'Windows wants a restart to finish'
            }
            if ($wasBlocked) {
                $details += 'Its network was blocked and is unblocked'
            }
            $details += @(Get-BlockWords $blocks)
            Remove-PreviousClient
            $out.Result = 'Removed'
            $out.Detail = $details -join '. '
            Write-Event ("The Rabbid Lab client was removed from this computer with Remove-RabbidLabClient.ps1 by $($me.Name). " +
                "It was connected to $($out.Server).")
        }
        else {
            $wasBlocked = Clear-NetworkBlock
            $blocks = Clear-ProgramBlocks
            $details = @()
            if ($wasBlocked) {
                $details += 'Its network was still blocked by the client that was here, and is unblocked'
            }
            $details += @(Get-BlockWords $blocks)
            Remove-PreviousClient
            $out.Result = 'Not installed'
            $out.Detail = $details -join '. '
        }
        Remove-Leftovers $hklm ($blocks.Left.Count -gt 0)
    }
    catch {
        $out.Result = 'Failed'
        $out.Detail = "$($_.Exception.Message)".Trim()
    }

    if ($Report) {
        Write-Report
    }
    $out
}

if (-not $ComputerName) {
    & $work $Check.IsPresent $Report
    return
}

$failed = @()
$remote = @{
    ComputerName = $ComputerName
    ScriptBlock = $work
    ArgumentList = $Check.IsPresent, ''
    ErrorAction = 'SilentlyContinue'
    ErrorVariable = 'failed'
}
$results = @(Invoke-Command @remote)
$results | Select-Object Computer, Result, Server, Detail

# off, or it doesn't take PowerShell remoting
foreach ($name in $ComputerName | Where-Object { $_ -notin $results.PSComputerName }) {
    $why = $failed | Where-Object { "$($_.TargetObject)" -eq $name } | Select-Object -First 1
    $detail = 'No answer'
    if ($why) {
        $detail = ("$($why.Exception.Message)" -split "`r?`n")[0].Trim()
    }
    [pscustomobject] @{ Computer = $name; Result = 'Not reached'; Server = ''; Detail = $detail }
}
