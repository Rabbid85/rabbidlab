# starts the server we just built with an empty data folder, then has the client join it, check in twice and download its update.
# build.ps1 publishes nothing when this fails, a client that can't check in can't be updated either
param(
    [Parameter(Mandatory)] [string] $Server,
    [Parameter(Mandatory)] [string] $Version,
    [int] $Port
)
$ErrorActionPreference = 'Stop'

# as an administrator the client would write to the settings of the real one on this pc
$me = [Security.Principal.WindowsPrincipal] [Security.Principal.WindowsIdentity]::GetCurrent()
if ($me.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'Build without administrator rights: the client check would change the client installed on this computer.'
}

$root = Split-Path $PSScriptRoot
$work = Join-Path $root 'artifacts\check-client'
$rollback = "$work\client\Service\rollback.txt"
$certificatePassword = 'check'

function Get-FreePort {
    $listener = New-Object Net.Sockets.TcpListener ([Net.IPAddress]::Loopback), 0
    $listener.Start()
    $listener.LocalEndpoint.Port
    $listener.Stop()
}

function New-Certificate([string] $path) {
    $key = New-Object Security.Cryptography.RSACng 2048
    $sha256 = [Security.Cryptography.HashAlgorithmName]::SHA256
    $padding = [Security.Cryptography.RSASignaturePadding]::Pkcs1
    $request = New-Object Security.Cryptography.X509Certificates.CertificateRequest 'CN=localhost', $key, $sha256, $padding
    $certificate = $request.CreateSelfSigned([DateTimeOffset]::Now.AddDays(-1), [DateTimeOffset]::Now.AddDays(1))
    [IO.File]::WriteAllBytes($path, $certificate.Export('Pfx', $certificatePassword))
    $certificate
}

function Get-Fingerprint($certificate) {
    $hash = [Security.Cryptography.SHA256]::Create().ComputeHash($certificate.RawData)
    [BitConverter]::ToString($hash).Replace('-', '')
}

function Start-Server {
    $console = '--Kestrel:Endpoints:Console'
    $start = @{
        FilePath = $Server
        ArgumentList = @(
            "${console}:Url=$address"
            "${console}:Certificate:Path=`"$work\check.pfx`""
            "${console}:Certificate:Password=$certificatePassword"
        )
        WorkingDirectory = Split-Path $Server
        WindowStyle = 'Hidden'
        RedirectStandardOutput = "$work\server.log"
        RedirectStandardError = "$work\server.err"
        PassThru = $true
    }
    Start-Process @start
}

# gives back its exit code, or -1 when it took longer than 40 seconds
function Invoke-Client([string] $with) {
    $client = Start-Process "$work\program\RabbidLab-Client.exe" -ArgumentList $with -WindowStyle Hidden -PassThru

    # powershell forgets the exit code unless somebody asked for the handle
    $null = $client.Handle
    if (-not $client.WaitForExit(40000)) {
        $client.Kill()
        return -1
    }
    $client.ExitCode
}

function Read-ClientStatus {
    try {
        Get-Content "$work\client\status.json" -Raw | ConvertFrom-Json
    }
    catch {
        $null
    }
}

function Assert-Joins {
    for ($i = 0; $i -lt 40 -and (Invoke-Client '--check-in') -ne 0; $i++) {
        if ($running.HasExited) {
            throw "The server ended by itself: $(Get-Content "$work\server.err" -Raw)"
        }
        Start-Sleep -Milliseconds 500
    }
    $first = Read-ClientStatus
    if ($first.state -ne 'waiting') {
        throw "The client did not join the server: $($first.state) $($first.problem)"
    }

    # again, now as the one the server knows
    if ((Invoke-Client '--check-in') -ne 0) {
        throw "The client joined, and its next check-in failed: $((Read-ClientStatus).problem)"
    }
    $second = Read-ClientStatus
    if ($second.id -ne $first.id) {
        throw 'The client did not keep its identity between two check-ins.'
    }
    if ($second.version -ne $Version -or $second.serverVersion -ne $Version) {
        throw "The client is $($second.version) and was told $($second.serverVersion), not $Version."
    }
}

function Assert-Download([string] $msi) {
    $got = "$work\client.msi"
    & "$env:SystemRoot\System32\curl.exe" -skf -o $got "$address/api/clients/download"
    if ($LASTEXITCODE -or (Get-FileHash $got).Hash -ne (Get-FileHash $msi).Hash) {
        throw 'The server did not hand out the client MSI that was built.'
    }
}

function Set-Rollback([string] $from) {
    Set-Content $rollback (@(
        "from=$Version"
        "to=$Version"
        "folder=$work\program"
        "server=$from"
        "fingerprint=$env:RABBIDLAB_FINGERPRINT"
    ) -join "`r`n")
}

# before the rollback blames the client it asks whether the server answers at all
function Assert-Rollback {
    Set-Rollback $address
    if ((Invoke-Client '--rollback --try') -ne 0) {
        throw 'The rollback check could not reach the server.'
    }

    $nobody = 'https://localhost:1'
    Set-Rollback $nobody
    $env:RABBIDLAB_SERVER = $nobody
    if ((Invoke-Client '--rollback --try') -ne 1) {
        throw 'The rollback check says a server that is off answers.'
    }
}

$saved = @{}
foreach ($name in 'RABBIDLAB_DATA', 'RABBIDLAB_SERVER', 'RABBIDLAB_FINGERPRINT', 'RABBIDLAB_CLIENT_DATA') {
    $saved[$name] = [Environment]::GetEnvironmentVariable($name)
}
if (Test-Path $work) {
    Remove-Item $work -Recurse -Force
}
New-Item -ItemType Directory -Force "$work\server", "$work\client" | Out-Null

$running = $null
try {
    # only a debug build takes its server and its folder from the environment
    $project = Join-Path $root 'Src\Client\RabbidLab.Client\RabbidLab.Client.csproj'
    dotnet build $project -c Debug -p:Version=$Version -o "$work\program" --nologo -v q | Out-Null
    if ($LASTEXITCODE) {
        throw 'The client did not build for the check.'
    }

    $address = "https://localhost:$(if ($Port) { $Port } else { Get-FreePort })"
    $certificate = New-Certificate "$work\check.pfx"
    $env:RABBIDLAB_DATA = "$work\server"
    $env:RABBIDLAB_SERVER = $address
    $env:RABBIDLAB_FINGERPRINT = Get-Fingerprint $certificate
    $env:RABBIDLAB_CLIENT_DATA = "$work\client"
    $running = Start-Server
    Assert-Joins

    $msi = Join-Path (Split-Path $Server) 'Client\RabbidLab-Client.msi'
    $handsOut = ''
    if (Test-Path $msi) {
        Assert-Download $msi
        $handsOut = ', and the server hands out its MSI'
    }
    Assert-Rollback
    "Client $Version checked in with the new server$handsOut"
}
finally {
    if ($running -and -not $running.HasExited) {
        Stop-Process -Id $running.Id -Force
        $running.WaitForExit(5000) | Out-Null
    }
    foreach ($name in $saved.Keys) {
        [Environment]::SetEnvironmentVariable($name, $saved[$name])
    }
    Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
}
