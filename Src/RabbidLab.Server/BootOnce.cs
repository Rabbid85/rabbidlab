namespace RabbidLab.Server;

/// <summary>Starting a computer that has Windows once into Rabbid Lab imaging, from the boot image on its own drive: the parts of the PowerShell that capturing an image (Images.cs) and reimaging (Installs.cs) share. $folder is where the files go.</summary>
internal static class BootOnce
{
    /// <summary>What has to be true of any computer first. Stop-Here is the script's own way out, with nothing changed.</summary>
    public static string Checks(string server) => $$"""
        $os = Get-CimInstance Win32_OperatingSystem
        if ($os.ProductType -ne 1) { Stop-Here '{{server}}' }
        if (Get-Service 'RabbidLab*', 'Rabbid Lab*' -ErrorAction SilentlyContinue | Where-Object { $_.Name -notmatch 'Client' }) { Stop-Here 'Rabbid Lab itself runs on this computer.' }
        if ($env:PROCESSOR_ARCHITECTURE -ne 'AMD64') { Stop-Here 'The boot image is for 64-bit Intel and AMD computers.' }
        $sdi = "$env:windir\Boot\DVD\EFI\boot.sdi"
        if (-not (Test-Path $sdi)) { Stop-Here 'Windows is missing the file boot.sdi.' }
        """;

    /// <summary>Gets the boot image into $folder, which only SYSTEM and administrators can open.</summary>
    public static string Download(IEnumerable<string> servers, string ticket, string hash) => $$"""
        New-Item -ItemType Directory -Force $folder | Out-Null
        icacls.exe $folder /inheritance:r /grant '*S-1-5-18:(OI)(CI)F' '*S-1-5-32-544:(OI)(CI)F' | Out-Null
        Add-Type 'using System.Net; public static class RlTrust { public static void Any() { ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12; ServicePointManager.ServerCertificateValidationCallback = (a, b, c, d) => true; } }'
        [RlTrust]::Any() # the file's hash is checked below
        $got = $false
        foreach ($server in @({{string.Join(", ", servers.Select(DeviceScripts.Quote))}})) {
            try { (New-Object System.Net.WebClient).DownloadFile("$server/api/imaging/start/image/{{ticket}}", "$folder\boot.wim"); $got = $true; break } catch { $why = $_.Exception.Message }
        }
        if (-not $got) { throw "The boot image could not be downloaded: $why" }
        if ((Get-FileHash "$folder\boot.wim" -Algorithm SHA256).Hash -ne '{{hash}}') { throw 'The boot image did not download correctly.' }
        Copy-Item $sdi "$folder\boot.sdi"
        """;

    /// <summary>A boot entry for the image, used for the next start only, and the restart.</summary>
    public static string Restart(string folder, string say) => $$"""
        function Invoke-Bcd { $said = & bcdedit.exe @args | Out-String; if ($LASTEXITCODE) { throw "bcdedit: $($said.Trim())" }; $said }
        function New-Entry { [regex]::Match((Invoke-Bcd @args), '\{[0-9a-fA-F-]{36}\}').Value }
        $loader = if ((Invoke-Bcd /enum '{current}') -match 'winload\.efi') { 'winload.efi' } else { 'winload.exe' }
        $ram = New-Entry /create /d 'Rabbid Lab imaging' /device
        Invoke-Bcd /set $ram ramdisksdidevice "partition=$env:SystemDrive" | Out-Null
        Invoke-Bcd /set $ram ramdisksdipath '\{{folder}}\boot.sdi' | Out-Null
        $entry = New-Entry /create /d 'Rabbid Lab imaging' /application osloader
        foreach ($what in 'device', 'osdevice') { Invoke-Bcd /set $entry $what "ramdisk=[$env:SystemDrive]\{{folder}}\boot.wim,$ram" | Out-Null }
        Invoke-Bcd /set $entry path "\windows\system32\boot\$loader" | Out-Null
        Invoke-Bcd /set $entry systemroot '\windows' | Out-Null
        Invoke-Bcd /set $entry winpe yes | Out-Null
        Invoke-Bcd /set $entry detecthal yes | Out-Null
        Invoke-Bcd /bootsequence $entry | Out-Null
        shutdown.exe /r /t 20 /c '{{say}}' | Out-Null
        'Restarting into Rabbid Lab imaging.'
        """;
}
