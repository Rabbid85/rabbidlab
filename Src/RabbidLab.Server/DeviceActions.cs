using System.Security.Cryptography;
using System.Text;

namespace RabbidLab.Server;

/// <summary>the actions we come with. Plain scripts, so an old client can run a new one</summary>
public static class DeviceActions
{
    /// <summary>minutes before a restart, and the most you can pick</summary>
    public const int UsualTimer = 5;
    public const int LongestTimer = 24 * 60;
    public const int MessageMost = 250;

    private const string ClientServiceName = "RabbidLabClient";

    private static readonly string Warning = $"Your administrator is restarting this computer in {Time(UsualTimer)}. Save your work.";

    // Sysnative is there for 32-bit PowerShell, it gets a System32 without these tools
    private const string FindTool = """
        function Tool($name) { @("$env:windir\Sysnative\$name", "$env:windir\System32\$name") | Where-Object { Test-Path $_ } | Select-Object -First 1 }
        """;

    // whoever has an explorer.exe is signed in, console or RDP
    private const string Sessions = $$"""
        $ids = @(Get-Process -Name explorer -ErrorAction SilentlyContinue | Select-Object -ExpandProperty SessionId -Unique)
        if (-not $ids) { 'Nobody is signed in.'; exit 0 }
        {{FindTool}}
        """;

    /// <summary>1 minute, 30 minutes, 2 hours</summary>
    public static string Time(int minutes)
    {
        var isHours = minutes >= 60 && minutes % 60 == 0;
        var count = isHours ? minutes / 60 : minutes;
        var unit = isHours ? "hour" : "minute";
        return count == 1 ? $"1 {unit}" : $"{count} {unit}s";
    }

    public static JobStep PowerShellStep(string title, int minutes, string script) => new()
    {
        Title = title,
        Language = DeviceScripts.PowerShell,
        Minutes = minutes,
        Text = DeviceScripts.Clean(script),
    };

    public static JobStep Restart(int timer = UsualTimer) => Power("Restart", "/r", "restarting", timer);

    public static JobStep Shutdown(int timer = UsualTimer) => Power("Shut down", "/s", "shutting down", timer);

    public static JobStep RestartIfNeeded() => PowerShellStep("Restart if a restart is pending", 2, $$"""
        $keys = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired',
            'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending'
        if (-not ($keys | Where-Object { Test-Path $_ })) {
            'Windows is not waiting for a restart.'
            exit 0
        }
        shutdown.exe /r /t 300 /c "{{Warning}}" /d p:2:17
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
        'The computer restarts in 5 minutes.'
        """);

    /// <summary>disconnects everybody, their apps keep running</summary>
    public static JobStep Lock() => PowerShellStep("Lock", 2, $$"""
        {{Sessions}}
        $tool = Tool 'tsdiscon.exe'
        if (-not $tool) { 'This edition of Windows has no tsdiscon.exe to lock with.'; exit 1 }
        $locked = 0
        foreach ($id in $ids) { & $tool $id 2>&1 | ForEach-Object { "Session ${id}: $_" }; if ($LASTEXITCODE -eq 0) { $locked++ } }
        if ($locked -eq 0) { 'No session could be locked.'; exit 1 }
        "Locked $locked session(s). Their apps keep running, and getting back in takes their password."
        """);

    /// <summary>right now, whatever they didn't save is gone</summary>
    public static JobStep SignOut() => PowerShellStep("Sign everyone out", 2, $$"""
        {{Sessions}}
        $tool = Tool 'logoff.exe'
        if (-not $tool) { 'This edition of Windows has no logoff.exe.'; exit 1 }
        $out = 0
        foreach ($id in $ids) { & $tool $id 2>&1 | ForEach-Object { "Session ${id}: $_" }; if ($LASTEXITCODE -eq 0) { $out++ } }
        if ($out -eq 0) { 'Nobody could be signed out.'; exit 1 }
        "Signed out $out session(s)."
        """);

    /// <summary>quser leaves the session name out for a disconnected one, so the ID can be in either column</summary>
    public static JobStep SignOutUser(string username) => PowerShellStep($"Sign out {username}", 2, $$"""
        {{FindTool}}
        $name = {{DeviceScripts.Quote(username)}}
        $quser = Tool 'quser.exe'
        $logoff = Tool 'logoff.exe'
        if (-not $quser -or -not $logoff) { 'This edition of Windows has no quser.exe or logoff.exe.'; exit 1 }
        $ids = @(& $quser 2>$null | Select-Object -Skip 1 | ForEach-Object {
            $c = $_.Trim().TrimStart('>') -split '\s+'
            if ($c[0] -ieq $name) { if ($c[1] -match '^\d+$') { $c[1] } elseif ($c[2] -match '^\d+$') { $c[2] } }
        })
        if ($ids.Count -eq 0) { "$name is not signed in here."; exit 0 }
        foreach ($id in $ids) { & $logoff $id 2>&1 | ForEach-Object { "Session ${id}: $_" } }
        "Signed out $name from $($ids.Count) session(s)."
        """);

    /// <summary>makes it try again now, even a version it rolled back. The restart runs on its own, or it would kill itself</summary>
    public static JobStep UpdateClient() => PowerShellStep("Update the client", 2, $$"""
        $data = Join-Path $env:ProgramData 'Rabbid Lab Client'
        Remove-Item -LiteralPath (Join-Path $data 'last-update.txt'), (Join-Path $data 'Service\update-failed.txt') -Force -ErrorAction SilentlyContinue
        Set-Content -LiteralPath (Join-Path $data 'Service\update-anyway.txt') -Value 'yes' -ErrorAction SilentlyContinue
        $restart = 'timeout /t 8 /nobreak >nul & net stop {{ClientServiceName}} & net start {{ClientServiceName}}'
        Start-Process -FilePath "$env:windir\System32\cmd.exe" -ArgumentList '/c', $restart -WindowStyle Hidden
        'The client restarts in a few seconds and installs the version this server has.'
        """);

    /// <summary>SYSTEM can't refresh a user's policy, so that half is a scheduled task in their session</summary>
    public static JobStep GpUpdate() => PowerShellStep("Run gpupdate", 10, """
        $tool = Join-Path $env:windir 'Sysnative\gpupdate.exe'
        if (-not (Test-Path $tool)) { $tool = Join-Path $env:windir 'System32\gpupdate.exe' }
        & $tool /target:computer /force /wait:300 2>&1 | Where-Object { $_ -and "$_".Trim() } | ForEach-Object { "$_".Trim() }
        $code = $LASTEXITCODE
        if (Get-Process explorer -ErrorAction SilentlyContinue) {
            $name = 'Rabbid Lab gpupdate'
            $action = New-ScheduledTaskAction -Execute $tool -Argument '/target:user /force'
            $who = New-ScheduledTaskPrincipal -GroupId 'S-1-5-4' -RunLevel Limited
            Register-ScheduledTask -TaskName $name -Action $action -Principal $who -Force | Out-Null
            Start-ScheduledTask -TaskName $name
            Start-Sleep -Seconds 45
            Unregister-ScheduledTask -TaskName $name -Confirm:$false
            'User policy refreshed for everyone signed in.'
        } else { 'Nobody is signed in, so only computer policy was refreshed.' }
        exit $code
        """);

    /// <summary>null when it can be sent</summary>
    public static string? MessageProblem(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return "Enter a message.";
        }

        return text.Trim().Length > MessageMost ? $"Messages can be up to {MessageMost} characters." : null;
    }

    /// <summary>pops up for everybody signed in, gone after an hour</summary>
    public static JobStep Message(string text)
    {
        // msg.exe wants one line, and Windows PowerShell breaks on double quotes
        var line = string.Join(' ', text.Trim().Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)).Replace('"', '\'');

        return PowerShellStep("Send a message", 2, $$"""
            {{Sessions}}
            $tool = Tool 'msg.exe'
            if (-not $tool) { 'This edition of Windows has no msg.exe.'; exit 1 }
            & $tool * /TIME:3600 {{DeviceScripts.Quote(line)}} 2>&1
            if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
            "Shown to $($ids.Count) session(s)."
            """);
    }

    /// <summary>for the activity log, proves exactly what ran</summary>
    public static string Fingerprint(IEnumerable<JobStep> steps)
    {
        var text = string.Join("\n---\n", steps.Select(step => $"{step.Language}\n{step.Text}"));
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }

    // "now" is still 5 seconds, or the client never gets to report back
    private static JobStep Power(string title, string flag, string doing, int timer)
    {
        var warning = $"Your administrator is {doing} this computer in {Time(timer)}. Save your work.";
        var options = timer == 0 ? "/f /t 5" : $"/t {timer * 60} /c \"{warning}\"";
        var when = timer == 0 ? "now" : $"in {Time(timer)}";

        return new JobStep
        {
            Title = title,
            Language = DeviceScripts.Command,
            Minutes = 2,
            Text = DeviceScripts.Clean($"""
                @echo off
                shutdown.exe /a >nul 2>&1
                shutdown.exe {flag} {options} /d p:0:0
                if errorlevel 1 exit /b %errorlevel%
                echo The computer is {doing} {when}.
                """),
        };
    }
}
