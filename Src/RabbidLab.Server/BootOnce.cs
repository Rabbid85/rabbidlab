namespace RabbidLab.Server;

/// <summary>which of the media to get, where from, and the hash it has to have</summary>
internal sealed record BootDownload(IEnumerable<string> Servers, string Ticket, string Hash);

/// <summary>powershell that starts a computer into Rabbid Lab imaging once, for captures and reimaging</summary>
internal static class BootOnce
{
    /// <summary>what any computer has to pass first, the script brings its own Stop-Here</summary>
    public static string Checks(string server) => $$"""
        $os = Get-CimInstance Win32_OperatingSystem
        if ($os.ProductType -ne 1) { Stop-Here '{{server}}' }
        $ours = Get-Service 'RabbidLab*', 'Rabbid Lab*' -ErrorAction SilentlyContinue | Where-Object { $_.Name -notmatch 'Client' }
        if ($ours) { Stop-Here 'Rabbid Lab itself runs on this computer.' }
        if ($env:PROCESSOR_ARCHITECTURE -ne 'AMD64') { Stop-Here 'The boot image is for 64-bit Intel and AMD computers.' }
        $sdi = "$env:windir\Boot\DVD\EFI\boot.sdi"
        if (-not (Test-Path $sdi)) { Stop-Here 'Windows is missing the file boot.sdi.' }
        """;

    /// <summary>the hash is what makes it safe to skip the certificate check</summary>
    public const string TrustAnyServer = """
        Add-Type '
        using System.Net;
        public static class RlTrust
        {
            public static void Any()
            {
                ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
                ServicePointManager.ServerCertificateValidationCallback = (a, b, c, d) => true;
            }
        }'
        [RlTrust]::Any() # the file's hash is checked below
        """;

    /// <summary>$got says whether one of the servers had it, $why has the last problem</summary>
    public static string TryServers(BootDownload download, string what, string target) => $$"""
        $got = $false
        foreach ($server in @({{string.Join(", ", download.Servers.Select(DeviceScripts.Quote))}})) {
            try {
                (New-Object System.Net.WebClient).DownloadFile("$server/api/imaging/start/{{what}}/{{download.Ticket}}", {{target}})
                $got = $true
                break
            }
            catch { $why = $_.Exception.Message }
        }
        """;

    /// <summary>gets the boot image into $folder, which only SYSTEM and administrators can open</summary>
    public static string Download(BootDownload image) => $$"""
        New-Item -ItemType Directory -Force $folder | Out-Null
        icacls.exe $folder /inheritance:r /grant '*S-1-5-18:(OI)(CI)F' '*S-1-5-32-544:(OI)(CI)F' | Out-Null
        {{TrustAnyServer}}
        {{TryServers(image, "image", "\"$folder\\boot.wim\"")}}
        if (-not $got) { throw "The boot image could not be downloaded: $why" }
        $hash = (Get-FileHash "$folder\boot.wim" -Algorithm SHA256).Hash
        if ($hash -ne '{{image.Hash}}') { throw 'The boot image did not download correctly.' }
        Copy-Item $sdi "$folder\boot.sdi"
        """;

    /// <summary>a boot entry for the next start only, then the restart</summary>
    public static string Restart(string folder, string say) => $$"""
        function Invoke-Bcd {
            $said = & bcdedit.exe @args | Out-String
            if ($LASTEXITCODE) { throw "bcdedit: $($said.Trim())" }
            $said
        }
        function New-Entry { [regex]::Match((Invoke-Bcd @args), '\{[0-9a-fA-F-]{36}\}').Value }
        $loader = if ((Invoke-Bcd /enum '{current}') -match 'winload\.efi') { 'winload.efi' } else { 'winload.exe' }
        $ram = New-Entry /create /d 'Rabbid Lab imaging' /device
        Invoke-Bcd /set $ram ramdisksdidevice "partition=$env:SystemDrive" | Out-Null
        Invoke-Bcd /set $ram ramdisksdipath '\{{folder}}\boot.sdi' | Out-Null
        $entry = New-Entry /create /d 'Rabbid Lab imaging' /application osloader
        $ramdisk = "ramdisk=[$env:SystemDrive]\{{folder}}\boot.wim,$ram"
        Invoke-Bcd /set $entry device $ramdisk | Out-Null
        Invoke-Bcd /set $entry osdevice $ramdisk | Out-Null
        Invoke-Bcd /set $entry path "\windows\system32\boot\$loader" | Out-Null
        Invoke-Bcd /set $entry systemroot '\windows' | Out-Null
        Invoke-Bcd /set $entry winpe yes | Out-Null
        Invoke-Bcd /set $entry detecthal yes | Out-Null
        Invoke-Bcd /bootsequence $entry | Out-Null
        shutdown.exe /r /t 20 /c '{{say}}' | Out-Null
        'Restarting into Rabbid Lab imaging.'
        """;
}
