# stops the build when the client changed and ClientVersion in RabbidLab.Server.csproj did not
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$project = 'Src/RabbidLab.Server/RabbidLab.Server.csproj'

# everything the client's MSI is built from
$parts = 'Src/Client/RabbidLab.Client', 'Src/Client/Installer', 'Src/Utilities/Shared', 'Src/RabbidLab.Server/rabbidlab.ico'

function Read-ClientVersion([string[]] $lines) {
    if (($lines -join "`n") -match '<ClientVersion>([\d.]+)</ClientVersion>') {
        $Matches[1]
    }
}

$now = Read-ClientVersion (Get-Content (Join-Path $root $project))
$release = (Select-Xml -Path (Join-Path $root $project) -XPath '//Version').Node.InnerText
if (-not $now) {
    throw "$project has no ClientVersion."
}
if ([version] $now -gt [version] $release) {
    throw "ClientVersion $now is newer than the release, $release. It is the release the client last changed in."
}

# raised, and not committed yet
if ($now -ne (Read-ClientVersion (git -C $root show "HEAD:$project"))) {
    return "Client $now is new in this build"
}

$raised = git -C $root log -1 --format=%H '-G<ClientVersion>[0-9.]+</ClientVersion>' -- $project
if ($LASTEXITCODE -or -not $raised) {
    throw 'Git could not say when ClientVersion was last raised.'
}

$changed = @(git -C $root diff --name-only $raised -- $parts)
if ($LASTEXITCODE) {
    throw 'Git could not compare the client with the one released.'
}
$changed += @(git -C $root ls-files --others --exclude-standard -- $parts)
if ($LASTEXITCODE) {
    throw 'Git could not list the new files of the client.'
}
if ($changed) {
    throw "The client changed after its version $now was set: $($changed -join ', '). Raise ClientVersion to $release in $project, " +
        "or the computers that have $now never get the change. Nothing was built."
}

"Client $now has not changed"
