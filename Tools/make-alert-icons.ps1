# makes the square icon Discord shows beside an alert, one for each picture in Assets\alerts. Edge draws them
#   powershell -File Tools\make-alert-icons.ps1
$ErrorActionPreference = 'Stop'

$size = 512
$root = Split-Path -Parent $PSScriptRoot
$icons = Join-Path $root 'Src\RabbidLab.Server\wwwroot\Assets\alerts\icons'
$work = Join-Path $root 'artifacts\alert-icons'

$red = '#F23F43'
$green = '#23A55A'
$amber = '#F0B232'
$grey = '#9AA1B5'
$violet = '#7B7FFF'

# what is on the tile
$pulse = '<path d="M64 108h18l13-35 17 70 14-35h26"/>'
$triangle = '<path d="M108 69 152 145H64Z"/><path d="M108 101v20M108 134v.01"/>'
$shield = '<path d="M108 60 150 76v32c0 26-18 41-42 49-24-8-42-23-42-49V76Z"/><path d="M108 88v24M108 130v.01"/>'
$circle = '<circle cx="108" cy="108" r="40"/><path d="M108 91v.01M108 107v21"/>'
$bell = '<path d="M80 124v-24a28 28 0 0 1 56 0v24l8 10H72Z"/><path d="M98 147h20"/>'
$stack = '<rect x="70" y="69" width="76" height="28" rx="13"/><rect x="70" y="99" width="76" height="28" rx="13"/><path d="M74 146h68"/>'
$screen = '<rect x="66" y="68" width="84" height="58" rx="5"/><path d="M108 126v17M90 145h36"/>'
$screenOff = $screen + '<path d="m97 86 22 22m0-22-22 22"/>'
$screenOn = $screen + '<path d="m95 98 9 9 18-20"/>'

# what is on its badge
$cross = '<path d="m177 177 26 26m0-26-26 26"/>'
$tick = '<path d="m172 191 12 12 24-26"/>'
$mark = '<path d="M190 171v23M190 209v.01"/>'
$letter = '<path d="M190 171v.01M190 187v22"/>'
$spark = '<path fill="#fff" stroke="none" d="M190 168c2 14 8 20 22 22-14 2-20 8-22 22-2-14-8-20-22-22 14-2 20-8 22-22Z"/>'

# the names are AlertCard's pictures, the colours are ChannelCards.CardColor's
$pictures = [ordered]@{
    down     = $red, $pulse, $cross
    many     = $red, $stack, $cross
    offline  = $red, $screenOff, $cross
    critical = $red, $shield, $mark
    up       = $green, $pulse, $tick
    online   = $green, $screenOn, $tick
    warn     = $amber, $triangle, $mark
    warning  = $amber, $triangle, $mark
    info     = $grey, $circle, $letter
    test     = $violet, $bell, $spark
}

function Find-Edge {
    foreach ($programs in ${env:ProgramFiles(x86)}, $env:ProgramFiles) {
        $edge = "$programs\Microsoft\Edge\Application\msedge.exe"
        if (Test-Path $edge) {
            return $edge
        }
    }
    throw 'Microsoft Edge is not installed.'
}

# the tile with a bite out of its corner, the glyph with a glow, and the badge in the bite. Nothing behind them
function Get-Drawing([string] $colour, [string] $glyph, [string] $badge) {
    $line = 'fill="none" stroke-width="9" stroke-linecap="round" stroke-linejoin="round"'
    @"
<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 240 240" width="$size" height="$size">
  <defs>
    <linearGradient id="tile" x1="0" y1="0" x2="0" y2="1">
      <stop offset="0" stop-color="#2c2f3b"/>
      <stop offset="1" stop-color="#20222b"/>
    </linearGradient>
    <mask id="bite" maskUnits="userSpaceOnUse" x="0" y="0" width="240" height="240">
      <rect width="240" height="240" fill="#fff"/>
      <circle cx="190" cy="190" r="53" fill="#000"/>
    </mask>
    <filter id="glow" x="-50%" y="-50%" width="200%" height="200%">
      <feGaussianBlur stdDeviation="5"/>
    </filter>
  </defs>
  <g mask="url(#bite)">
    <rect x="6" y="6" width="204" height="204" rx="44" fill="url(#tile)" stroke="#3a3d4b" stroke-width="2"/>
    <g $line stroke="$colour" filter="url(#glow)" opacity=".55">$glyph</g>
  </g>
  <g $line stroke="$colour">$glyph</g>
  <circle cx="190" cy="190" r="44" fill="$colour"/>
  <g $line stroke="#fff">$badge</g>
</svg>
"@
}

function New-Icon([string] $name, [string] $drawing) {
    $page = Join-Path $work "$name.html"
    $png = Join-Path $icons "$name.png"
    $style = 'html,body{margin:0;background:transparent}svg{display:block}'
    [IO.File]::WriteAllText($page, "<!doctype html><style>$style</style>$drawing")
    if (Test-Path $png) {
        Remove-Item $png -Force
    }

    $edge = Start-Process (Find-Edge) -PassThru -Wait -ArgumentList @(
        '--headless'
        '--disable-gpu'
        '--hide-scrollbars'
        '--default-background-color=00000000'
        "--window-size=$size,$size"
        "--user-data-dir=`"$(Join-Path $work 'edge')`""
        "--screenshot=`"$png`""
        "`"$(([Uri] $page).AbsoluteUri)`""
    )
    if (-not (Test-Path $png)) {
        throw "Edge did not draw $name (exit $($edge.ExitCode))."
    }
}

New-Item -ItemType Directory -Force $icons, $work | Out-Null
foreach ($name in $pictures.Keys) {
    $colour, $glyph, $badge = $pictures[$name]
    New-Icon $name (Get-Drawing $colour $glyph $badge)
    "$name.png"
}
