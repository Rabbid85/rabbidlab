# builds the installer and the uninstaller into artifacts\
#   -Dev                   Rabbid Lab Dev, it installs beside the release
#   -Release               for people, without it you get a test build that the release replaces
#   -Preview               only Setup's pages, in artifacts\setup-preview. Run it with --snapshot <folder> for pictures of them
#   -Stage Console|Setup   one half of it, so the console can be code-signed in between
#   -Stage Client          just the client
#   -KeepClient            puts the client that's already built (and signed) in the MSI
param(
    [switch] $Preview,
    [switch] $Dev,
    [switch] $Release,
    [ValidateSet('All', 'Console', 'Setup', 'Client')] [string] $Stage = 'All',
    [switch] $KeepClient
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem

$root = Split-Path -Parent $PSScriptRoot
$server = Join-Path $root 'Src\RabbidLab.Server'
$client = Join-Path $root 'Src\Client'
$setup = Join-Path $PSScriptRoot 'Setup\RabbidLab.Setup.csproj'
$artifacts = Join-Path $root 'artifacts'

function Get-ProjectValue([string] $name) {
    (Select-Xml -Path (Join-Path $server 'RabbidLab.Server.csproj') -XPath "//$name").Node.InnerText
}

$version = Get-ProjectValue 'Version'
$clientVersion = Get-ProjectValue 'ClientVersion'

# the two editions get their own names and folders, so they never mix
if ($Dev) {
    $name = 'RabbidLab-Dev'
    $suffix = '-dev'
    $edition = '-p:Dev=true'
}
else {
    $name = 'RabbidLab'
    $suffix = ''
    $edition = '-p:Dev=false'
}

$testBuild = if ($Release) { '-p:TestBuild=false' } else { '-p:TestBuild=true' }
$publish = Join-Path $artifacts "publish$suffix"
$clientOut = Join-Path $artifacts "client$suffix"
$clientMsi = Join-Path $clientOut 'msi\RabbidLab-Client.msi'

if (-not $Preview) {
    & (Join-Path $PSScriptRoot 'check-client-version.ps1')
}

function Invoke-Dotnet([string] $problem, [string[]] $with) {
    dotnet @with
    if ($LASTEXITCODE) {
        throw $problem
    }
}

function Clear-Folder([string] $path) {
    if (Test-Path $path) {
        Remove-Item $path -Recurse -Force
    }
}

# a virus scanner can hold a new exe for a moment, so it gets a few tries
function Remove-Leftover([string] $path) {
    for ($try = 1; Test-Path $path; $try++) {
        try {
            Remove-Item $path -Recurse -Force -ErrorAction Stop
        }
        catch {
            if ($try -eq 20) {
                throw
            }
            Start-Sleep -Seconds 1
        }
    }
}

function Publish-Console {
    Clear-Folder $publish
    $restore = @($server, '-r', 'win-x64', '-p:SelfContained=true', $edition, "-p:Version=$version")
    $build = @(
        'publish', $server, '-c', 'Release', '-r', 'win-x64', '--self-contained', '--no-restore', '-o', $publish,
        '-p:DebugType=None', '-p:DebugSymbols=false', $edition, $testBuild, "-p:Version=$version"
    )

    # publish has a restore of its own, but it sometimes loses win-x64
    dotnet restore @restore
    if ($LASTEXITCODE) {
        throw 'Restoring the console failed.'
    }

    dotnet @build
    if ($LASTEXITCODE) {
        'Publishing the console failed; restoring and trying once more.'
        dotnet restore @restore --force
        Invoke-Dotnet 'Publishing the console failed.' $build
    }
}

function Build-Client {
    Clear-Folder $clientOut
    $build = @(
        'build', (Join-Path $client 'RabbidLab.Client\RabbidLab.Client.csproj'), '--no-incremental', '-c', 'Release',
        "-p:Version=$clientVersion"
    )
    Invoke-Dotnet 'Building the client failed.' ($build + '-o', $clientOut)

    # in a folder of its own, a second build into the same one deletes the first exe
    $guardOut = Join-Path $clientOut 'guard'
    Invoke-Dotnet 'Building the client guard failed.' ($build + '-p:Guard=true', '-o', $guardOut)
    Move-Item (Join-Path $guardOut 'RabbidLab-Client-Guard.exe*') $clientOut
    Remove-Leftover $guardOut
}

# an MSI with an old exe in it removes the client when it updates
function Assert-ClientExe {
    foreach ($program in 'RabbidLab-Client.exe', 'RabbidLab-Client-Guard.exe') {
        $exe = Join-Path $clientOut $program
        if (-not (Test-Path $exe)) {
            throw "No $program to put in the MSI: build.ps1 -Stage Client first."
        }

        $made = [Diagnostics.FileVersionInfo]::GetVersionInfo($exe).FileVersion
        if ($made -ne "$clientVersion.0") {
            throw "The file version of $program is $made, not $clientVersion.0: it would not replace an older one. Nothing was published."
        }
    }
}

function Build-ClientMsi {
    foreach ($old in 'bin', 'obj') {
        Clear-Folder (Join-Path $client "Installer\$old")
    }
    Invoke-Dotnet 'Building the client MSI failed.' @(
        'build', (Join-Path $client 'Installer\RabbidLab.Client.Installer.wixproj'), '--no-incremental', '-c', 'Release',
        "-p:Version=$clientVersion", "-p:ClientDir=$clientOut", '-o', (Join-Path $clientOut 'msi')
    )
}

function Assert-ClientMsi {
    # in a process of its own, or this one keeps the file open and it can't be deleted later
    $reader = Join-Path $PSScriptRoot 'read-msi.ps1'
    $msi = powershell.exe -NoProfile -ExecutionPolicy Bypass -File $reader $clientMsi | ConvertFrom-Json
    if ($msi.Exe -ne "$clientVersion.0" -or $msi.GuardExe -ne "$clientVersion.0" -or $msi.Product -ne $clientVersion) {
        throw "The client MSI holds RabbidLab-Client.exe $($msi.Exe) and RabbidLab-Client-Guard.exe $($msi.GuardExe) " +
            "as product $($msi.Product), not ${clientVersion}: it would not replace an older client. Nothing was published."
    }

    # the old client goes last (Package.wxs). With another id here, removing it deletes the service the new one just installed
    $components = @{
        Program = '{F40E4F28-4A72-5B70-91B4-2ECCE0A41EC2}'
        Guard = '{5296EBD5-0AA9-5706-8F38-59E9A173C5AC}'
    }
    foreach ($name in $components.Keys) {
        if ($msi.$name -ne $components.$name) {
            throw "The client MSI's $name component is $($msi.$name), not $($components.$name): " +
                'an update would remove the client it had just installed. Nothing was published.'
        }
    }
    if ($msi.GuardService -ne 'Guard') {
        throw "The guard service is in the client MSI's $($msi.GuardService) component, not Guard: " +
            'it would run RabbidLab-Client.exe. Nothing was published.'
    }
    if ($msi.Execute -le 0 -or $msi.RemoveOld -le $msi.Execute -or $msi.Finalize -le $msi.RemoveOld) {
        throw "The client MSI removes the old client at $($msi.RemoveOld), not between InstallExecute ($($msi.Execute)) " +
            "and InstallFinalize ($($msi.Finalize)): a failed update would leave no client. Nothing was published."
    }

    "Client MSI: RabbidLab-Client.exe and RabbidLab-Client-Guard.exe $($msi.Exe), product $($msi.Product), old client removed last"
}

# the console hands these out, and they're on the release page too
function Add-ClientFiles {
    $handout = Join-Path $publish 'Client'
    $msi = Join-Path $handout 'RabbidLab-Client.msi'
    $policy = Join-Path $handout 'RabbidLab-Client-Policy.zip'
    New-Item -ItemType Directory -Force $handout | Out-Null
    Copy-Item $clientMsi $msi -Force

    # a client that can't check in can't be updated either
    & (Join-Path $PSScriptRoot 'check-client.ps1') -Server (Join-Path $publish 'RabbidLab.Server.exe') -Version $clientVersion

    Clear-Folder $policy
    [IO.Compression.ZipFile]::CreateFromDirectory((Join-Path $client 'Policy'), $policy)
    Copy-Item $msi (Join-Path $artifacts "RabbidLab-Client-$clientVersion.msi") -Force
    Copy-Item $policy (Join-Path $artifacts "RabbidLab-Client-Policy-$version.zip") -Force
    Remove-Item $clientOut -Recurse -Force
}

# it has a version of its own, so the boot media is only made again when this changes
function Add-ImagingTool {
    Invoke-Dotnet 'Building the imaging tool failed.' @(
        'build', (Join-Path $client 'RabbidLab.Imaging\RabbidLab.Imaging.csproj'), '--no-incremental', '-c', 'Release',
        '-o', (Join-Path $publish 'Imaging')
    )
}

function Build-Setup {
    if (-not (Test-Path $publish)) {
        throw "Nothing to package: build.ps1 -Stage Console first ($publish is missing)."
    }

    # an open Setup locks the exe we're about to replace
    if (Get-Process | Where-Object { $_.Name -like "$name-Setup*" -or $_.Name -like "$name-Uninstall*" }) {
        throw 'Close any open Rabbid Lab Setup window, then build again.'
    }

    $payload = Join-Path $artifacts "payload$suffix.zip"
    $setupOut = Join-Path $artifacts "setup$suffix"
    $removerOut = Join-Path $artifacts "uninstaller$suffix"
    $installer = Join-Path $artifacts "$name-Setup-$version.exe"
    $remover = Join-Path $artifacts "$name-Uninstall-$version.exe"

    Clear-Folder $payload
    [IO.Compression.ZipFile]::CreateFromDirectory($publish, $payload, [IO.Compression.CompressionLevel]::Optimal, $false)
    Invoke-Dotnet 'Building Setup failed.' @(
        'build', $setup, '--no-incremental', '-c', 'Release', $edition, "-p:Version=$version", "-p:PayloadZip=$payload", '-o', $setupOut
    )

    # same program with no console in it, it can only remove
    Invoke-Dotnet 'Building the uninstaller failed.' @(
        'build', $setup, '--no-incremental', '-c', 'Release', '-p:Uninstaller=true', $edition, "-p:Version=$version", '-o', $removerOut
    )
    Copy-Item (Join-Path $removerOut "$name-Uninstall.exe") $remover -Force
    Copy-Item (Join-Path $setupOut "$name-Setup.exe") $installer -Force

    foreach ($leftover in $setupOut, $removerOut, $publish, $payload) {
        Remove-Leftover $leftover
    }
    Remove-OldBuilds

    foreach ($file in $installer, $remover, (Join-Path $artifacts "RabbidLab-Client-$clientVersion.msi")) {
        '{0}  ({1:N1} MB)' -f $file, ((Get-Item $file).Length / 1MB)
    }
}

function Remove-OldBuilds {
    $keep = @(
        "$name-Setup-$version.exe"
        "$name-Uninstall-$version.exe"
        "RabbidLab-Client-$clientVersion.msi"
        "RabbidLab-Client-Policy-$version.zip"
    )
    foreach ($ours in "$name-Setup-*.exe", "$name-Uninstall-*.exe", 'RabbidLab-Client-*.msi', 'RabbidLab-Client-Policy-*.zip') {
        Get-ChildItem $artifacts -File | Where-Object { $_.Name -like $ours -and $_.Name -notin $keep } | Remove-Item -Force
    }
}

if ($Preview) {
    Invoke-Dotnet 'Building Setup failed.' @(
        'build', $setup, '--no-incremental', '-c', 'Release', '-p:Preview=true', $edition, "-p:Version=$version",
        '-o', (Join-Path $artifacts "setup-preview$suffix")
    )
    return
}

if ($Stage -eq 'Client') {
    Build-Client
    "Client built to $clientOut"
    return
}

if ($Stage -ne 'Setup') {
    Publish-Console
    if (-not $KeepClient) {
        Build-Client
    }
    Assert-ClientExe
    Build-ClientMsi
    Assert-ClientMsi
    Add-ClientFiles
    Add-ImagingTool
}

if ($Stage -eq 'Console') {
    "Console published to $publish"
    return
}

Build-Setup
