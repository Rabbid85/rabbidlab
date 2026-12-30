# makes rabbidlab.ico and rabbidlab-dev.ico out of the two favicons. Edge draws them, Windows gets every size it asks for
#   powershell -File Tools\make-icons.ps1
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$drawnSize = 512
$sizes = 16, 20, 24, 32, 40, 48, 64, 256
$root = Split-Path -Parent $PSScriptRoot
$server = Join-Path $root 'Src\RabbidLab.Server'
$work = Join-Path $root 'artifacts\icons'

function Find-Edge {
    foreach ($programs in ${env:ProgramFiles(x86)}, $env:ProgramFiles) {
        $edge = "$programs\Microsoft\Edge\Application\msedge.exe"
        if (Test-Path $edge) {
            return $edge
        }
    }
    throw 'Microsoft Edge is not installed.'
}

function New-Picture([string] $svg, [string] $png) {
    $image = ([Uri] (Join-Path $server "wwwroot\$svg")).AbsoluteUri
    $page = Join-Path $work 'page.html'
    $style = 'html,body{margin:0;background:transparent}' +
        "img{display:block;width:${drawnSize}px;height:${drawnSize}px}"
    [IO.File]::WriteAllText($page, "<!doctype html><style>$style</style><img src=`"$image`">")
    if (Test-Path $png) {
        Remove-Item $png -Force
    }

    $edge = Start-Process (Find-Edge) -PassThru -Wait -ArgumentList @(
        '--headless'
        '--disable-gpu'
        '--hide-scrollbars'
        '--allow-file-access-from-files'
        '--default-background-color=00000000'
        "--window-size=$drawnSize,$drawnSize"
        "--user-data-dir=`"$(Join-Path $work 'edge')`""
        "--screenshot=`"$png`""
        "`"$(([Uri] $page).AbsoluteUri)`""
    )
    if (-not (Test-Path $png)) {
        throw "Edge did not draw $svg (exit $($edge.ExitCode))."
    }
}

function Resize-Picture([Drawing.Bitmap] $from, [int] $size) {
    $to = New-Object Drawing.Bitmap $size, $size, ([Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $canvas = [Drawing.Graphics]::FromImage($to)
    $canvas.InterpolationMode = 'HighQualityBicubic'
    $canvas.PixelOffsetMode = 'HighQuality'
    $canvas.CompositingQuality = 'HighQuality'
    $all = New-Object Drawing.Rectangle 0, 0, $size, $size
    $canvas.DrawImage($from, $all, 0, 0, $from.Width, $from.Height, [Drawing.GraphicsUnit]::Pixel)
    $canvas.Dispose()
    $to
}

# the biggest one is a png, Windows wants the rest as bitmaps
function Get-IconBytes([Drawing.Bitmap] $picture) {
    $bytes = New-Object IO.MemoryStream
    if ($picture.Width -ge 256) {
        $picture.Save($bytes, [Drawing.Imaging.ImageFormat]::Png)
    }
    else {
        Write-Bitmap $picture (New-Object IO.BinaryWriter $bytes)
    }

    # the comma, or powershell takes the array apart
    , $bytes.ToArray()
}

function Write-Bitmap([Drawing.Bitmap] $picture, [IO.BinaryWriter] $to) {
    $size = $picture.Width

    # BITMAPINFOHEADER, twice as high as it is because the mask counts too
    $to.Write([int] 40)
    $to.Write([int] $size)
    $to.Write([int] ($size * 2))
    $to.Write([int16] 1)
    $to.Write([int16] 32)
    $to.Write((New-Object byte[] 24))

    # bottom row first
    for ($y = $size - 1; $y -ge 0; $y--) {
        for ($x = 0; $x -lt $size; $x++) {
            $color = $picture.GetPixel($x, $y)
            $to.Write([byte[]] ($color.B, $color.G, $color.R, $color.A))
        }
    }

    # an empty mask, the colors have their own alpha
    $maskRow = [int] ([Math]::Ceiling($size / 32.0) * 4)
    $to.Write((New-Object byte[] ($maskRow * $size)))
    $to.Flush()
}

function Save-Icon([string] $png, [string] $ico) {
    $drawn = New-Object Drawing.Bitmap $png
    $entries = foreach ($size in $sizes) {
        $picture = Resize-Picture $drawn $size
        , (Get-IconBytes $picture)
        $picture.Dispose()
    }
    $drawn.Dispose()

    $bytes = New-Object IO.MemoryStream
    $to = New-Object IO.BinaryWriter $bytes
    $to.Write([int16] 0)
    $to.Write([int16] 1)
    $to.Write([int16] $sizes.Count)

    # where the first picture starts, after the header and the list
    $at = 6 + 16 * $sizes.Count
    for ($i = 0; $i -lt $sizes.Count; $i++) {
        # 0 means 256
        $side = $sizes[$i] % 256
        $to.Write([byte[]] ($side, $side, 0, 0))
        $to.Write([int16] 1)
        $to.Write([int16] 32)
        $to.Write([int] $entries[$i].Length)
        $to.Write([int] $at)
        $at += $entries[$i].Length
    }
    foreach ($entry in $entries) {
        $to.Write($entry)
    }
    $to.Flush()

    [IO.File]::WriteAllBytes($ico, $bytes.ToArray())
    "$ico  ($($bytes.Length) bytes)"
}

New-Item -ItemType Directory -Force $work | Out-Null
foreach ($edition in ('favicon', 'rabbidlab'), ('favicon-dev', 'rabbidlab-dev')) {
    $svg, $ico = $edition
    $png = Join-Path $work "$svg.png"
    New-Picture "$svg.svg" $png
    Save-Icon $png (Join-Path $server "$ico.ico")
}
