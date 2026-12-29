namespace RabbidLab.Server;

/// <summary>the PowerShell that installs a winget package</summary>
public static class WingetScripts
{
    public static string Install(DeviceApp app)
    {
        var install = InstallPackage(app.Winget, app.Name);
        return app.Extensions.Count > 0 ? $"{install}\n{AddExtensions(app.Extensions)}" : install;
    }

    // SYSTEM has no winget on its PATH, so it has to be found first
    private static string InstallPackage(string id, string name) => $$"""
        $id = {{DeviceScripts.Quote(id)}}
        $name = {{DeviceScripts.Quote(name)}}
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

    // extensions are per user and SYSTEM can't add them, so a task does it as each user
    private static string AddExtensions(IReadOnlyList<VsCodeExtension> extensions) => $$"""
        $cli = Join-Path $env:ProgramFiles 'Microsoft VS Code\bin\code.cmd'
        if (-not (Test-Path $cli)) { "VS Code is not under $env:ProgramFiles, so its extensions were not set up."; exit 1 }
        $extensions = @({{string.Join(", ", extensions.Select(e => DeviceScripts.Quote(e.Id)))}})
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
