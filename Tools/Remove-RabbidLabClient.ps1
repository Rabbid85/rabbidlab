<#
.SYNOPSIS
Takes the Rabbid Lab client off a computer when its server is gone.

.DESCRIPTION
The client can only be uninstalled when its Rabbid Lab server allows it (Devices, Uninstall now) or with the
computer's uninstall code. If the server was removed first, nothing can allow it any more. This script clears the
lock and uninstalls the client. If the client had blocked the computer's network (Devices, Block network), the block is
taken away too, also on a computer whose client is already gone. It needs administrator rights on the computer, and it
leaves a line in the computer's Application event log.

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
    [string[]]$ComputerName,
    [switch]$Check,
    [string]$Report
)

# Everything done on one computer. Sent as it is to the others with -ComputerName.
$work = {
    param([bool]$Check, [string]$Report)
    $ErrorActionPreference = 'Stop'
    $keyPath = 'SOFTWARE\Rabbid Lab\Client'
    $data = Join-Path $env:ProgramData 'Rabbid Lab Client'
    $out = [pscustomobject]@{ Computer = $env:COMPUTERNAME; Result = ''; Server = ''; Detail = '' }
    try {
        # The 64-bit registry, whichever PowerShell this is.
        $hklm = [Microsoft.Win32.RegistryKey]::OpenBaseKey([Microsoft.Win32.RegistryHive]::LocalMachine, [Microsoft.Win32.RegistryView]::Registry64)

        # The client in Windows' list of installed programs.
        $product = $null
        $list = $hklm.OpenSubKey('SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall')
        foreach ($name in $list.GetSubKeyNames()) {
            if ($name -notlike '{*') { continue }
            $entry = $list.OpenSubKey($name)
            if ($entry.GetValue('DisplayName') -eq 'Rabbid Lab Client' -and $entry.GetValue('WindowsInstaller') -eq 1) { $product = $name }
            $entry.Close()
        }
        $list.Close()

        $locked = $false
        $key = $hklm.OpenSubKey($keyPath)
        if ($key) {
            $out.Server = [string]$key.GetValue('Server')
            $locked = $key.GetValue('RemovalAllowed') -ne 'yes'
            $key.Close()
        }

        if ($Check) {
            $out.Result = if (-not $product) { 'Not installed' } elseif ($locked) { 'Installed, locked' } else { 'Installed, not locked' }
            return $out
        }

        $me = [Security.Principal.WindowsIdentity]::GetCurrent()
        if (-not ([Security.Principal.WindowsPrincipal]$me).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
            throw 'This needs administrator rights. Start PowerShell with Run as administrator.'
        }

        # A network block the client put on (Devices, Block network) stays in Windows when the client goes: it is taken
        # away first, by the same keys the client uses (its NetBlock.cs). Nothing happens when there is none.
        $unblocked = $false
        try {
            if (-not ('RabbidLabNet' -as [type])) {
                Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
public static class RabbidLabNet {
    [DllImport("fwpuclnt.dll")] static extern uint FwpmEngineOpen0(IntPtr server, uint authn, IntPtr identity, IntPtr session, out IntPtr engine);
    [DllImport("fwpuclnt.dll")] static extern uint FwpmEngineClose0(IntPtr engine);
    [DllImport("fwpuclnt.dll")] static extern uint FwpmFilterDeleteByKey0(IntPtr engine, ref Guid key);
    [DllImport("fwpuclnt.dll")] static extern uint FwpmSubLayerDeleteByKey0(IntPtr engine, ref Guid key);
    [DllImport("fwpuclnt.dll")] static extern uint FwpmProviderDeleteByKey0(IntPtr engine, ref Guid key);
    // How many of the client's rules were there and are gone; -1 when Windows' filtering engine would not open.
    public static int Clear() {
        IntPtr engine;
        if (FwpmEngineOpen0(IntPtr.Zero, 10, IntPtr.Zero, IntPtr.Zero, out engine) != 0) return -1;
        var removed = 0;
        try {
            for (var n = 0; n < 64; n++) {
                var key = new Guid(0xb0b2a6f4, 0x52c1, 0x4d0e, 0x9c, 0x7e, 0x5a, 0x1f, 0x3c, 0x8d, 0x7f, (byte) n);
                if (FwpmFilterDeleteByKey0(engine, ref key) == 0) removed++;
            }
            var layer = new Guid("b0b2a6f4-52c1-4d0e-9c7e-5a1f3c8d7e11");
            if (FwpmSubLayerDeleteByKey0(engine, ref layer) == 0) removed++;
            var owner = new Guid("b0b2a6f4-52c1-4d0e-9c7e-5a1f3c8d7e10");
            FwpmProviderDeleteByKey0(engine, ref owner);
        }
        finally { FwpmEngineClose0(engine); }
        return removed;
    }

    [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
    [DllImport("advapi32.dll", SetLastError = true)] static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern bool LookupPrivilegeValue(string system, string name, out long luid);
    [StructLayout(LayoutKind.Sequential, Pack = 1)] struct Privilege { public int Count; public long Luid; public int Attributes; }
    [DllImport("advapi32.dll", SetLastError = true)] static extern bool AdjustTokenPrivileges(IntPtr token, bool disableAll, ref Privilege state, int length, IntPtr previous, IntPtr returned);
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern IntPtr OpenSCManager(string machine, string database, uint access);
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern IntPtr OpenService(IntPtr manager, string name, uint access);
    [DllImport("advapi32.dll", SetLastError = true)] static extern bool SetServiceObjectSecurity(IntPtr service, uint information, byte[] descriptor);
    [DllImport("advapi32.dll")] static extern bool CloseServiceHandle(IntPtr handle);
    // A service of the client's back to Windows' usual permissions. While a computer is locked the client leaves
    // administrators unable to stop its services, so the service is taken into the administrators' ownership first,
    // which an administrator may always do. False when there is no such service or Windows refused.
    public static bool Usual(string name) {
        IntPtr token;
        long luid;
        if (OpenProcessToken(GetCurrentProcess(), 0x28, out token) && LookupPrivilegeValue(null, "SeTakeOwnershipPrivilege", out luid)) {
            var take = new Privilege { Count = 1, Luid = luid, Attributes = 2 };
            AdjustTokenPrivileges(token, false, ref take, 0, IntPtr.Zero, IntPtr.Zero);
        }
        var manager = OpenSCManager(null, null, 1);
        if (manager == IntPtr.Zero) return false;
        try {
            var owned = OpenService(manager, name, 0x00080000);
            if (owned != IntPtr.Zero) {
                var owner = new RawSecurityDescriptor("O:BA");
                var ownerBytes = new byte[owner.BinaryLength];
                owner.GetBinaryForm(ownerBytes, 0);
                SetServiceObjectSecurity(owned, 1, ownerBytes);
                CloseServiceHandle(owned);
            }
            var service = OpenService(manager, name, 0x00040000);
            if (service == IntPtr.Zero) return false;
            try {
                var usual = new RawSecurityDescriptor("D:(A;;CCLCSWRPWPDTLOCRRC;;;SY)(A;;CCDCLCSWRPWPDTLOCRSDRCWDWO;;;BA)(A;;CCLCSWLOCRRC;;;IU)(A;;CCLCSWLOCRRC;;;SU)");
                var bytes = new byte[usual.BinaryLength];
                usual.GetBinaryForm(bytes, 0);
                return SetServiceObjectSecurity(service, 4, bytes);
            }
            finally { CloseServiceHandle(service); }
        }
        finally { CloseServiceHandle(manager); }
    }
}
'@
            }
        }
        catch { }
        $unblock = { try { [RabbidLabNet]::Clear() -gt 0 } catch { $false } }

        if ($product) {
            # The client's services first: while the main one runs, it locks the uninstall again every minute, and its
            # second service starts it again. On a locked computer administrators may not stop either, so each is put
            # back to Windows' usual permissions before it is stopped.
            foreach ($name in 'RabbidLabClientGuard', 'RabbidLabClient') { try { [void][RabbidLabNet]::Usual($name) } catch { } }
            $guard = Get-Service RabbidLabClientGuard -ErrorAction SilentlyContinue
            if ($guard -and $guard.Status -ne 'Stopped') {
                Stop-Service -InputObject $guard -Force
                $guard.WaitForStatus('Stopped', [TimeSpan]::FromSeconds(30))
            }
            $service = Get-Service RabbidLabClient -ErrorAction SilentlyContinue
            if ($service) {
                if ($service.Status -eq 'StartPending') {
                    try { $service.WaitForStatus('Running', [TimeSpan]::FromSeconds(30)) } catch { }
                    $service.Refresh()
                }
                if ($service.Status -ne 'Stopped') {
                    Stop-Service -InputObject $service -Force
                    $service.WaitForStatus('Stopped', [TimeSpan]::FromSeconds(30))
                }
            }
            # The tray icons too, so nothing holds the program's file open.
            Get-Process RabbidLab-Client -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
            # With the service stopped, nothing puts a block back.
            $unblocked = & $unblock

            # What ties the client to its server goes, then the mark its installer looks for is set.
            $key = $hklm.CreateSubKey($keyPath)
            foreach ($name in 'LastContact', 'UninstallCode', 'UnlockAfterDays', 'CodeUnlockedUntil', 'CodeUsed', 'RemovalUntil') { $key.DeleteValue($name, $false) }
            $key.SetValue('RemovalAllowed', 'yes', [Microsoft.Win32.RegistryValueKind]::String)
            $key.Close()
            Remove-Item (Join-Path $data 'identity.dat') -Force -ErrorAction SilentlyContinue

            $msi = Start-Process (Join-Path $env:SystemRoot 'System32\msiexec.exe') -ArgumentList "/x $product /qn /norestart" -Wait -PassThru
            # 0 is done, 3010 is done and wants a restart, 1605 is that it was gone already.
            if ($msi.ExitCode -notin 0, 3010, 1605) {
                throw "Windows Installer returned $($msi.ExitCode). The client is unlocked now: uninstall it from Installed apps."
            }
            $out.Result = 'Removed'
            if ($msi.ExitCode -eq 3010) { $out.Detail = 'Windows wants a restart to finish' }
            if ($unblocked) { $out.Detail = ("$($out.Detail). Its network was blocked and is unblocked").TrimStart('.', ' ') }
            try {
                if (-not [Diagnostics.EventLog]::SourceExists('Rabbid Lab Client')) { [Diagnostics.EventLog]::CreateEventSource('Rabbid Lab Client', 'Application') }
                [Diagnostics.EventLog]::WriteEntry('Rabbid Lab Client', "The Rabbid Lab client was removed from this computer with Remove-RabbidLabClient.ps1 by $($me.Name). It was connected to $($out.Server).", 'Warning', 4101)
            }
            catch { }
        }
        else {
            # A client taken off while its network was blocked leaves the block behind: it goes now.
            $unblocked = & $unblock
            $out.Result = 'Not installed'
            if ($unblocked) { $out.Detail = 'Its network was still blocked by the client that was here, and is unblocked' }
        }

        # What the client's installer keeps for a reinstall: it points at the server that's gone.
        $hklm.DeleteSubKeyTree($keyPath, $false)
        $vendor = $hklm.OpenSubKey('SOFTWARE\Rabbid Lab')
        if ($vendor) {
            $empty = $vendor.SubKeyCount -eq 0 -and $vendor.ValueCount -eq 0
            $vendor.Close()
            if ($empty) { $hklm.DeleteSubKey('SOFTWARE\Rabbid Lab', $false) }
        }
        Remove-Item $data -Recurse -Force -ErrorAction SilentlyContinue
    }
    catch {
        $out.Result = 'Failed'
        $out.Detail = "$($_.Exception.Message)".Trim()
    }

    if ($Report) {
        # One file per computer. A computer that never had the client doesn't write over what an earlier run said.
        try {
            $file = Join-Path $Report "$env:COMPUTERNAME.txt"
            if ($out.Result -ne 'Not installed' -or -not (Test-Path $file)) {
                "$(Get-Date -Format s)`t$($out.Result)`t$($out.Detail)" | Set-Content $file -Encoding UTF8
            }
        }
        catch { }
    }
    $out
}

if (-not $ComputerName) {
    & $work $Check.IsPresent $Report
    return
}

$failed = @()
$results = @(Invoke-Command -ComputerName $ComputerName -ScriptBlock $work -ArgumentList $Check.IsPresent, '' -ErrorAction SilentlyContinue -ErrorVariable failed)
$results | Select-Object Computer, Result, Server, Detail
foreach ($name in $ComputerName | Where-Object { $_ -notin $results.PSComputerName }) {
    # Off, or PowerShell remoting isn't on there: the first line of what Windows said.
    $why = $failed | Where-Object { "$($_.TargetObject)" -eq $name } | Select-Object -First 1
    $detail = if ($why) { ("$($why.Exception.Message)" -split "`r?`n")[0].Trim() } else { 'No answer' }
    [pscustomobject]@{ Computer = $name; Result = 'Not reached'; Server = ''; Detail = $detail }
}
