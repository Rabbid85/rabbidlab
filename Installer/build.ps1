# Builds artifacts\RabbidLab-Setup-<version>.exe and its uninstaller: publish the console self-contained, zip it, build Setup with the zip inside.
#   -Stage Console|Setup   one half only, so the console can be code-signed in between
#   -Stage Client          only the client
#   -KeepClient            put the client already built (and signed) in the MSI
#   -Dev                   build Rabbid Lab Dev, which installs beside the release
#   -Preview               UI-only Setup in artifacts\setup-preview; run it with --snapshot <folder> for pictures of every page
param([switch]$Preview, [switch]$Dev, [switch]$Release, [ValidateSet('All', 'Console', 'Setup', 'Client')][string]$Stage = 'All', [switch]$KeepClient)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$server = Join-Path $root 'Src\RabbidLab.Server'
$setup = Join-Path $PSScriptRoot 'Setup\RabbidLab.Setup.csproj'
$artifacts = Join-Path $root 'artifacts'
$version = (Select-Xml -Path (Join-Path $server 'RabbidLab.Server.csproj') -XPath '//Version').Node.InnerText
$clientVersion = (Select-Xml -Path (Join-Path $server 'RabbidLab.Server.csproj') -XPath '//ClientVersion').Node.InnerText
# The dev build's switch, and what goes in its names (its own folders, so the two builds never mix).
$edition = if ($Dev) { '-p:Dev=true' } else { '-p:Dev=false' }
# A local build is a test build unless -Release (or built on GitHub).
$test = if ($Release -or $env:GITHUB_ACTIONS -eq 'true') { '-p:TestBuild=false' } else { '-p:TestBuild=true' }
$name = if ($Dev) { 'RabbidLab-Dev' } else { 'RabbidLab' }
$suffix = if ($Dev) { '-dev' } else { '' }
$publish = Join-Path $artifacts "publish$suffix"

if ($Preview) {
    dotnet build $setup --no-incremental -c Release -p:Preview=true $edition -p:Version=$version -o (Join-Path $artifacts "setup-preview$suffix")
    if ($LASTEXITCODE) { throw 'Building Setup failed.' }
    return
}

# A changed client with an old number would never reach the computers that have the old one.
& (Join-Path $PSScriptRoot 'check-client-version.ps1')

$client = Join-Path $root 'Src\Client'
$clientOut = Join-Path $artifacts "client$suffix"
if ($Stage -eq 'Client') {
    if (Test-Path $clientOut) { Remove-Item $clientOut -Recurse -Force }
    dotnet build (Join-Path $client 'RabbidLab.Client\RabbidLab.Client.csproj') --no-incremental -c Release -p:Version=$clientVersion -o $clientOut
    if ($LASTEXITCODE) { throw 'Building the client failed.' }
    "Client built to $clientOut"
    return
}

if ($Stage -ne 'Setup') {
    if (Test-Path $publish) { Remove-Item $publish -Recurse -Force }
    # Restore first, then publish with no restore: publish's own restore sometimes lost the win-x64 target. -p:Version stamps every file.
    dotnet restore $server -r win-x64 -p:SelfContained=true $edition -p:Version=$version
    if ($LASTEXITCODE) { throw 'Restoring the console failed.' }
    foreach ($try in 1, 2) {
        dotnet publish $server -c Release -r win-x64 --self-contained --no-restore -o $publish -p:DebugType=None -p:DebugSymbols=false $edition $test -p:Version=$version
        if (-not $LASTEXITCODE) { break }
        if ($try -eq 2) { throw 'Publishing the console failed.' }
        'Publishing the console failed; restoring and trying once more.'
        dotnet restore $server -r win-x64 -p:SelfContained=true --force $edition -p:Version=$version
    }
    # Build the client (Src\Client): its MSI and GPO template go inside the console (Client\) and beside the installer.
    if (-not $KeepClient) {
        if (Test-Path $clientOut) { Remove-Item $clientOut -Recurse -Force }
        dotnet build (Join-Path $client 'RabbidLab.Client\RabbidLab.Client.csproj') --no-incremental -c Release -p:Version=$clientVersion -o $clientOut
        if ($LASTEXITCODE) { throw 'Building the client failed.' }
    } elseif (-not (Test-Path (Join-Path $clientOut 'RabbidLab-Client.exe'))) {
        throw "No client to put in the MSI: build.ps1 -Stage Client first ($clientOut is missing)."
    }
    # The client's file version must be the project's ClientVersion. 1.1.444 shipped a stale MSI (exe version 0.0.0.0) and the upgrade removed the client. So bin and obj are wiped first and the built exe's version is checked before anything is published.
    $made = [Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $clientOut 'RabbidLab-Client.exe')).FileVersion
    if ($made -ne "$clientVersion.0") { throw "The client's file version is $made, not $clientVersion.0: it would not replace an older client. Nothing was published." }
    foreach ($old in 'bin', 'obj') { $p = Join-Path $client "Installer\$old"; if (Test-Path $p) { Remove-Item $p -Recurse -Force } }
    dotnet build (Join-Path $client 'Installer\RabbidLab.Client.Installer.wixproj') --no-incremental -c Release -p:Version=$clientVersion "-p:ClientDir=$clientOut" -o (Join-Path $clientOut 'msi')
    if ($LASTEXITCODE) { throw 'Building the client MSI failed.' }
    # Read back in a process of its own: when it ends nothing holds the MSI, which is copied and cleared away below.
    $reader = Join-Path $clientOut 'read-msi.ps1'
    Set-Content -Path $reader -Encoding ASCII -Value @'
param([string] $Msi)
$installer = New-Object -ComObject WindowsInstaller.Installer
$db = $installer.GetType().InvokeMember('OpenDatabase', 'InvokeMethod', $null, $installer, @($Msi, 0))
foreach ($ask in 'SELECT `Version` FROM `File` WHERE `File` = ''ClientExe''', 'SELECT `Value` FROM `Property` WHERE `Property` = ''ProductVersion''',
        'SELECT `ComponentId` FROM `Component` WHERE `Component` = ''Program''', 'SELECT `Sequence` FROM `InstallExecuteSequence` WHERE `Action` = ''InstallExecute''',
        'SELECT `Sequence` FROM `InstallExecuteSequence` WHERE `Action` = ''RemoveExistingProducts''', 'SELECT `Sequence` FROM `InstallExecuteSequence` WHERE `Action` = ''InstallFinalize''') {
    $view = $db.GetType().InvokeMember('OpenView', 'InvokeMethod', $null, $db, @($ask))
    [void]$view.GetType().InvokeMember('Execute', 'InvokeMethod', $null, $view, $null)
    $row = $view.GetType().InvokeMember('Fetch', 'InvokeMethod', $null, $view, $null)
    if ($row) { $row.GetType().InvokeMember('StringData', 'GetProperty', $null, $row, 1) } else { '' }
}
'@
    $read = @(powershell.exe -NoProfile -ExecutionPolicy Bypass -File $reader (Join-Path $clientOut 'msi\RabbidLab-Client.msi'))
    $inMsi = @{ exe = "$($read[0])"; product = "$($read[1])" }
    if ($inMsi.exe -ne "$clientVersion.0" -or $inMsi.product -ne $clientVersion) {
        throw "The client MSI holds RabbidLab-Client.exe $($inMsi.exe) as product $($inMsi.product), not ${clientVersion}: it would not replace an older client. Nothing was published."
    }
    # An upgrade removes the old client last (Package.wxs). That only works while the Program component keeps this GUID: with another, removing the old one deletes the service the new MSI just installed.
    $program = '{F40E4F28-4A72-5B70-91B4-2ECCE0A41EC2}'
    $order = @($read[3..5] | ForEach-Object { [int]"0$_" })
    if ("$($read[2])" -ne $program) { throw "The client MSI's Program component is $($read[2]), not ${program}: an update would remove the client it had just installed. Nothing was published." }
    if (-not ($order[0] -gt 0 -and $order[0] -lt $order[1] -and $order[1] -lt $order[2])) {
        throw "The client MSI removes the old client at $($order[1]), not between InstallExecute ($($order[0])) and InstallFinalize ($($order[2])): a failed update would leave no client. Nothing was published."
    }
    "Client MSI: RabbidLab-Client.exe $($inMsi.exe), product $($inMsi.product), old client removed last"
    $handout = Join-Path $publish 'Client'
    New-Item -ItemType Directory -Force $handout | Out-Null
    Copy-Item (Join-Path $clientOut 'msi\RabbidLab-Client.msi') (Join-Path $handout 'RabbidLab-Client.msi') -Force
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    # A client that can't check in can't be updated or repaired from the server either.
    & (Join-Path $PSScriptRoot 'check-client.ps1') -Server (Join-Path $publish 'RabbidLab.Server.exe') -Version $clientVersion
    $policyZip = Join-Path $handout 'RabbidLab-Client-Policy.zip'
    if (Test-Path $policyZip) { Remove-Item $policyZip -Force }
    [System.IO.Compression.ZipFile]::CreateFromDirectory((Join-Path $client 'Policy'), $policyZip)
    Copy-Item (Join-Path $handout 'RabbidLab-Client.msi') (Join-Path $artifacts "RabbidLab-Client-$clientVersion.msi") -Force
    Copy-Item $policyZip (Join-Path $artifacts "RabbidLab-Client-Policy-$version.zip") -Force
    Remove-Item $clientOut -Recurse -Force
    # The imaging tool that goes on the boot media (BootMedia.cs). Its version is its own, so the boot media is made again only when the tool changes.
    dotnet build (Join-Path $client 'RabbidLab.Imaging\RabbidLab.Imaging.csproj') --no-incremental -c Release -o (Join-Path $publish 'Imaging')
    if ($LASTEXITCODE) { throw 'Building the imaging tool failed.' }
    if ($Stage -eq 'Console') {
        "Console published to $publish"
        return
    }
}

if (-not (Test-Path $publish)) { throw "Nothing to package: build.ps1 -Stage Console first ($publish is missing)." }
# An open Setup window locks the installer, so the build can't replace it.
if (Get-Process | Where-Object { $_.Name -like "$name-Setup*" -or $_.Name -like "$name-Uninstall*" }) {
    throw 'Close any open Rabbid Lab Setup window, then build again.'
}

$payload = Join-Path $artifacts "payload$suffix.zip"
if (Test-Path $payload) { Remove-Item $payload -Force }
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory($publish, $payload, [System.IO.Compression.CompressionLevel]::Optimal, $false)

$out = Join-Path $artifacts "setup$suffix"
dotnet build $setup --no-incremental -c Release $edition -p:Version=$version "-p:PayloadZip=$payload" -o $out
if ($LASTEXITCODE) { throw 'Building Setup failed.' }
# The uninstaller on its own: the same program without the console inside, which only removes.
$removerOut = Join-Path $artifacts "uninstaller$suffix"
dotnet build $setup --no-incremental -c Release -p:Uninstaller=true $edition -p:Version=$version -o $removerOut
if ($LASTEXITCODE) { throw 'Building the uninstaller failed.' }
$remover = Join-Path $artifacts "$name-Uninstall-$version.exe"
Copy-Item (Join-Path $removerOut "$name-Uninstall.exe") $remover -Force

$exe = Join-Path $artifacts "$name-Setup-$version.exe"
Copy-Item (Join-Path $out "$name-Setup.exe") $exe -Force

# Leave only this version's installer and uninstaller.
# a virus scanner can hold a new exe for a moment, so it gets a few tries
function Remove-Leftover([string]$path) {
    for ($try = 1; Test-Path $path; $try++) {
        try {
            Remove-Item $path -Recurse -Force -ErrorAction Stop
        }
        catch {
            if ($try -eq 20) { throw }
            Start-Sleep -Seconds 1
        }
    }
}
foreach ($leftover in $out, $removerOut, $publish, $payload) {
    Remove-Leftover $leftover
}
Get-ChildItem $artifacts -File | Where-Object { $_.Name -like "$name-Setup-*.exe" -or $_.Name -like "$name-Uninstall-*.exe" } |
    Where-Object { $_.FullName -ne $exe -and $_.FullName -ne $remover } | Remove-Item -Force
Get-ChildItem $artifacts -File | Where-Object { ($_.Name -like 'RabbidLab-Client-*.msi' -or $_.Name -like 'RabbidLab-Client-Policy-*.zip') -and $_.Name -ne "RabbidLab-Client-$clientVersion.msi" -and $_.Name -ne "RabbidLab-Client-Policy-$version.zip" } | Remove-Item -Force
foreach ($f in $exe, $remover, (Join-Path $artifacts "RabbidLab-Client-$clientVersion.msi")) { '{0}  ({1:N1} MB)' -f $f, ((Get-Item $f).Length / 1MB) }
