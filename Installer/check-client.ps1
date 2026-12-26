# Starts the server that was just built on a spare port with an empty data folder, and has the client from the same source join it, check in twice and download its update.
# Nothing is published when any of it fails (build.ps1). A client that can't check in can't be updated either.
param([Parameter(Mandatory)][string]$Server, [Parameter(Mandatory)][string]$Version, [int]$Port = 18420)
$ErrorActionPreference = 'Stop'
# As an administrator the client being checked would write to this computer's own client settings.
if (([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { throw 'Build without administrator rights: the client check would change the client installed on this computer.' }
$root = Split-Path $PSScriptRoot
$work = Join-Path $root 'artifacts\check-client'
$saved = @{}
foreach ($n in 'RABBIDLAB_DATA', 'RABBIDLAB_SERVER', 'RABBIDLAB_FINGERPRINT', 'RABBIDLAB_CLIENT_DATA') { $saved[$n] = [Environment]::GetEnvironmentVariable($n) }
if (Test-Path $work) { Remove-Item $work -Recurse -Force }
New-Item -ItemType Directory -Force "$work\server", "$work\client" | Out-Null
$running = $null
try {
    # A debug build: only that one takes its server and folder from the environment.
    dotnet build (Join-Path $root 'Src\Client\RabbidLab.Client\RabbidLab.Client.csproj') -c Debug -p:Version=$Version -o "$work\program" --nologo -v q | Out-Null
    if ($LASTEXITCODE) { throw 'The client did not build for the check.' }
    $key = New-Object Security.Cryptography.RSACng 2048
    $ask = New-Object Security.Cryptography.X509Certificates.CertificateRequest 'CN=localhost', $key, ([Security.Cryptography.HashAlgorithmName]::SHA256), ([Security.Cryptography.RSASignaturePadding]::Pkcs1)
    $cert = $ask.CreateSelfSigned([DateTimeOffset]::Now.AddDays(-1), [DateTimeOffset]::Now.AddDays(1))
    [IO.File]::WriteAllBytes("$work\check.pfx", $cert.Export('Pfx', 'check'))
    $sha = [Security.Cryptography.SHA256]::Create()
    $env:RABBIDLAB_DATA = "$work\server"
    $running = Start-Process $Server -ArgumentList "--Kestrel:Endpoints:Console:Url=https://localhost:$Port", "--Kestrel:Endpoints:Console:Certificate:Path=`"$work\check.pfx`"", '--Kestrel:Endpoints:Console:Certificate:Password=check' `
        -WorkingDirectory (Split-Path $Server) -WindowStyle Hidden -PassThru -RedirectStandardOutput "$work\server.log" -RedirectStandardError "$work\server.err"
    $env:RABBIDLAB_SERVER = "https://localhost:$Port"
    $env:RABBIDLAB_FINGERPRINT = [BitConverter]::ToString($sha.ComputeHash($cert.RawData)).Replace('-', '')
    $env:RABBIDLAB_CLIENT_DATA = "$work\client"
    # One run of the client, with 40 seconds to end.
    function Run([string]$with) {
        $p = Start-Process "$work\program\RabbidLab-Client.exe" -ArgumentList $with -WindowStyle Hidden -PassThru
        $null = $p.Handle
        if (-not $p.WaitForExit(40000)) { $p.Kill(); return -1 }
        $p.ExitCode
    }
    $state = { try { Get-Content "$work\client\status.json" -Raw | ConvertFrom-Json } catch { $null } }
    for ($i = 0; $i -lt 40 -and (Run '--check-in') -ne 0; $i++) {
        if ($running.HasExited) { throw "The server ended by itself: $(Get-Content "$work\server.err" -Raw)" }
        Start-Sleep -Milliseconds 500
    }
    $first = & $state
    if ($first.state -ne 'waiting') { throw "The client did not join the server: $($first.state) $($first.problem)" }
    # Again with the identity it was given.
    if ((Run '--check-in') -ne 0) { throw "The client joined, and its next check-in failed: $((& $state).problem)" }
    $second = & $state
    if ($second.id -ne $first.id) { throw 'The client did not keep its identity between two check-ins.' }
    if ($second.version -ne $Version -or $second.serverVersion -ne $Version) { throw "The client is $($second.version) and was told $($second.serverVersion), not $Version." }
    # The update every client downloads is the MSI that was just built.
    $msi = Join-Path (Split-Path $Server) 'Client\RabbidLab-Client.msi'
    if (Test-Path $msi) {
        & "$env:SystemRoot\System32\curl.exe" -skf -o "$work\client.msi" "$env:RABBIDLAB_SERVER/api/clients/download"
        if ($LASTEXITCODE -or (Get-FileHash "$work\client.msi").Hash -ne (Get-FileHash $msi).Hash) { throw 'The server did not hand out the client MSI that was built.' }
    }
    # What the rollback asks before it blames the client: whether the server answers.
    Set-Content "$work\client\Service\rollback.txt" "from=$Version`r`nto=$Version`r`nfolder=$work\program`r`nserver=$env:RABBIDLAB_SERVER`r`nfingerprint=$env:RABBIDLAB_FINGERPRINT"
    if ((Run '--rollback --try') -ne 0) { throw 'The rollback check could not reach the server.' }
    Set-Content "$work\client\Service\rollback.txt" "from=$Version`r`nto=$Version`r`nfolder=$work\program`r`nserver=https://localhost:1`r`nfingerprint=$env:RABBIDLAB_FINGERPRINT"
    $env:RABBIDLAB_SERVER = 'https://localhost:1'
    if ((Run '--rollback --try') -ne 1) { throw 'The rollback check says a server that is off answers.' }
    "Client $Version checked in with server $Version$(if (Test-Path $msi) { ', and the server hands out its MSI' })"
} finally {
    if ($running -and -not $running.HasExited) { Stop-Process -Id $running.Id -Force; $running.WaitForExit(5000) | Out-Null }
    foreach ($n in $saved.Keys) { [Environment]::SetEnvironmentVariable($n, $saved[$n]) }
    if (Test-Path $work) { Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue }
}
