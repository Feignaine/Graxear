# Creates icon.ico for Graxify (and discord-icon.png, a 1024 px copy for the Discord Developer Portal).
#   make-icon.ps1               -> uses the Graxify logo, brand/logo.png (without it: draws the old mascot icon)
#   make-icon.ps1 picture.png   -> turns your own picture (PNG/JPG/BMP) into the icon (center-cropped to a square)
#   make-icon.ps1 -RefreshShell Graxify.exe -> asks Explorer to redraw that file's icon (it keeps old icons in memory)
param([string]$Image = '', [string]$Out = (Join-Path $PSScriptRoot 'icon.ico'), [string]$RefreshShell = '')

if ($RefreshShell) {
    Add-Type -Namespace Graxify -Name Shell -MemberDefinition @'
[System.Runtime.InteropServices.DllImport("shell32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
public static extern void SHChangeNotify(int eventId, uint flags, string item1, System.IntPtr item2);
[System.Runtime.InteropServices.DllImport("shell32.dll")]
public static extern void SHChangeNotify(int eventId, uint flags, System.IntPtr item1, System.IntPtr item2);
'@
    $target = (Resolve-Path -LiteralPath $RefreshShell).Path
    [Graxify.Shell]::SHChangeNotify(0x2000, 0x1005, $target, [IntPtr]::Zero)             # this file changed
    [Graxify.Shell]::SHChangeNotify(0x08000000, 0x1000, [IntPtr]::Zero, [IntPtr]::Zero)  # refresh icons everywhere
    "Explorer refreshed: $target"
    return
}

Add-Type -AssemblyName System.Drawing
$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256

function New-RoundedPath([float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $r * 2
    $path.AddArc($x, $y, $d, $d, 180, 90)
    $path.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $path.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $path.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    return $path
}

function Get-Color([string]$hex) { [System.Drawing.ColorTranslator]::FromHtml($hex) }

# Points given in a 100 x 100 design grid, scaled to the icon size.
function Get-Points([float]$scale, [float[]]$xy) {
    $points = New-Object 'System.Collections.Generic.List[System.Drawing.PointF]'
    for ($i = 0; $i -lt $xy.Count; $i += 2) { $points.Add((New-Object System.Drawing.PointF ($xy[$i] * $scale), ($xy[$i + 1] * $scale))) }
    return , $points.ToArray()
}

# Four-pointed anime sparkle with curved sides.
function New-SparklePath([float]$cx, [float]$cy, [float]$r) {
    $k = $r * 0.16
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $path.AddBezier($cx, $cy - $r, $cx + $k, $cy - $k, $cx + $k, $cy - $k, $cx + $r, $cy)
    $path.AddBezier($cx + $r, $cy, $cx + $k, $cy + $k, $cx + $k, $cy + $k, $cx, $cy + $r)
    $path.AddBezier($cx, $cy + $r, $cx - $k, $cy + $k, $cx - $k, $cy + $k, $cx - $r, $cy)
    $path.AddBezier($cx - $r, $cy, $cx - $k, $cy - $k, $cx - $k, $cy - $k, $cx, $cy - $r)
    $path.CloseFigure()
    return $path
}

# Fills a shape and draws its outline, the way anime line art does.
function Fill-Outlined($g, $brush, $pen, $path) {
    $g.FillPath($brush, $path)
    if ($pen) { $g.DrawPath($pen, $path) }
}

function New-PolygonPath([float]$scale, [float[]]$xy) {
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $path.AddPolygon((Get-Points $scale $xy))
    return $path
}

# One big anime eye: dark-to-lime iris, pupil, upper lash line and two highlights.
function Draw-AnimeEye($g, [float]$s, [float]$cx, [float]$cy, [bool]$leftEye, [bool]$detailed) {
    $w = 11.5; $h = 14.5
    $iris = New-Object System.Drawing.RectangleF (($cx - $w / 2) * $s), (($cy - $h / 2) * $s), ($w * $s), ($h * $s)
    $irisBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush $iris, (Get-Color '#1B2E12'), (Get-Color '#B9F56E'), 90
    $g.FillEllipse($irisBrush, $iris)
    if ($detailed) {
        $g.FillEllipse((New-Object System.Drawing.SolidBrush (Get-Color '#121B0C')), ($cx - 2.6) * $s, ($cy - 3.2) * $s, 5.2 * $s, 7.4 * $s)
        $lash = New-Object System.Drawing.Pen (Get-Color '#231B33'), (2.8 * $s)
        $lash.StartCap = 'Round'; $lash.EndCap = 'Round'
        $g.DrawArc($lash, ($cx - 6.6) * $s, ($cy - 7.9) * $s, 13.2 * $s, 15 * $s, 198, 144)
        $side = if ($leftEye) { -1 } else { 1 }
        $g.DrawLine($lash, ($cx + $side * 6.1) * $s, ($cy - 3.4) * $s, ($cx + $side * 8.6) * $s, ($cy - 6.2) * $s)
    }
    $white = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::White)
    $g.FillEllipse($white, ($cx - 4.6) * $s, ($cy - 5.4) * $s, 4.8 * $s, 4.8 * $s)
    if ($detailed) { $g.FillEllipse($white, ($cx + 1.5) * $s, ($cy + 2.3) * $s, 2.2 * $s, 2.2 * $s) }
}

function Draw-Default([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap $size, $size, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'; $g.PixelOffsetMode = 'HighQuality'
    $s = $size / 100.0
    $detailed = $size -ge 32
    $fine = $size -ge 64

    # Dark rounded square with a faint violet tint.
    $pad = [Math]::Max(0.5, $size * 0.04)
    $rect = New-Object System.Drawing.RectangleF $pad, $pad, ($size - 2 * $pad), ($size - 2 * $pad)
    $shape = New-RoundedPath $rect.X $rect.Y $rect.Width $rect.Height ($size * 0.24)
    $background = New-Object System.Drawing.Drawing2D.LinearGradientBrush $rect, (Get-Color '#373150'), (Get-Color '#141319'), 55
    $g.FillPath($background, $shape)

    $full = New-Object System.Drawing.RectangleF 0, 0, $size, $size
    $hair = New-Object System.Drawing.Drawing2D.LinearGradientBrush $full, (Get-Color '#E2D6FF'), (Get-Color '#9A84EE'), 90
    $skin = New-Object System.Drawing.SolidBrush (Get-Color '#FFE9DC')
    $pink = New-Object System.Drawing.SolidBrush (Get-Color '#FF9CC6')
    $lime = New-Object System.Drawing.Drawing2D.LinearGradientBrush $full, (Get-Color '#D2FF92'), (Get-Color '#97DE55'), 90
    $line = $null
    if ($detailed) {
        $line = New-Object System.Drawing.Pen (Get-Color '#2A2140'), ([Math]::Max(1.0, 1.7 * $s))
        $line.LineJoin = 'Round'
    }

    # Cat ears (drawn first so the hair hides their base), pink inside.
    foreach ($mirror in $false, $true) {
        $outer = @(21.0, 40.0, 39.0, 25.0, 16.0, 7.0)
        $inner = @(23.8, 33.5, 33.0, 26.5, 19.6, 13.6)
        if ($mirror) { for ($i = 0; $i -lt 6; $i += 2) { $outer[$i] = 100 - $outer[$i]; $inner[$i] = 100 - $inner[$i] } }
        Fill-Outlined $g $hair $line (New-PolygonPath $s $outer)
        $g.FillPolygon($pink, (Get-Points $s $inner))
    }

    # Back hair: round top and locks falling beside the face.
    $back = New-Object System.Drawing.Drawing2D.GraphicsPath
    $back.AddEllipse(19 * $s, 21 * $s, 62 * $s, 60 * $s)
    Fill-Outlined $g $hair $line $back
    foreach ($mirror in $false, $true) {
        $lock = @(20.0, 50.0, 30.0, 52.0, 31.0, 80.0, 24.0, 91.0, 18.0, 74.0)
        if ($mirror) { for ($i = 0; $i -lt $lock.Count; $i += 2) { $lock[$i] = 100 - $lock[$i] } }
        Fill-Outlined $g $hair $line (New-PolygonPath $s $lock)
    }

    # Face: round, with a soft chin.
    $face = New-Object System.Drawing.Drawing2D.GraphicsPath
    $face.AddArc(25 * $s, 38 * $s, 50 * $s, 44 * $s, 180, 180)
    $face.AddBezier(75 * $s, 60 * $s, 75 * $s, 77 * $s, 62 * $s, 87 * $s, 50 * $s, 87 * $s)
    $face.AddBezier(50 * $s, 87 * $s, 38 * $s, 87 * $s, 25 * $s, 77 * $s, 25 * $s, 60 * $s)
    $face.CloseFigure()
    Fill-Outlined $g $skin $line $face

    # Spiky bangs over the forehead.
    $bangs = New-Object System.Drawing.Drawing2D.GraphicsPath
    $bangs.AddArc(19 * $s, 21 * $s, 62 * $s, 60 * $s, 180, 180)
    $bangs.AddLines((Get-Points $s @(81.0, 51.0, 79.0, 58.0, 74.0, 47.0, 69.5, 56.0, 63.0, 45.0, 57.0, 54.0, 50.0, 43.0, 43.0, 54.0, 37.0, 45.0, 30.5, 56.0, 26.0, 47.0, 21.0, 58.0, 19.0, 51.0)))
    $bangs.CloseFigure()
    Fill-Outlined $g $hair $line $bangs

    # Headphones: band over the head, cups over the ears.
    $band = New-Object System.Drawing.Pen $lime, (6.5 * $s)
    $g.DrawArc($band, 15 * $s, 20 * $s, 70 * $s, 70 * $s, 185, 170)
    foreach ($x in 10, 76) {
        $cup = New-RoundedPath ($x * $s) (50 * $s) (14 * $s) (27 * $s) (6 * $s)
        Fill-Outlined $g $lime $line $cup
        if ($detailed) {
            $g.FillEllipse($pink, ($x + 4.5) * $s, 59.5 * $s, 5 * $s, 5 * $s)
        }
    }

    # Big sparkly eyes.
    Draw-AnimeEye $g $s 38.5 67 $true $detailed
    Draw-AnimeEye $g $s 61.5 67 $false $detailed

    if ($detailed) {
        # Blush, with the little anime hatching on larger sizes.
        $blush = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(170, (Get-Color '#FF8FB8')))
        $g.FillEllipse($blush, 27 * $s, 74.5 * $s, 10 * $s, 4.5 * $s)
        $g.FillEllipse($blush, 63 * $s, 74.5 * $s, 10 * $s, 4.5 * $s)
        if ($fine) {
            $hatch = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(200, (Get-Color '#FF6FA5'))), (0.9 * $s)
            foreach ($bx in 29.5, 32.0, 34.5, 65.5, 68.0, 70.5) { $g.DrawLine($hatch, ($bx + 1.2) * $s, 75.3 * $s, ($bx - 0.4) * $s, 78.0 * $s) }
        }
        # Cat mouth: a small "w".
        $mouth = New-Object System.Drawing.Pen (Get-Color '#5A2E3E'), ([Math]::Max(0.8, 1.3 * $s))
        $mouth.StartCap = 'Round'; $mouth.EndCap = 'Round'
        $g.DrawArc($mouth, 46.4 * $s, 76.2 * $s, 3.6 * $s, 3.4 * $s, 0, 180)
        $g.DrawArc($mouth, 50.0 * $s, 76.2 * $s, 3.6 * $s, 3.4 * $s, 0, 180)

        # Sparkles and a little music note.
        $white = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::White)
        $g.FillPath($white, (New-SparklePath (50 * $s) (11 * $s) (6 * $s)))
        $g.FillPath($white, (New-SparklePath (86 * $s) (87 * $s) (4.2 * $s)))
        $g.FillPath($white, (New-SparklePath (13 * $s) (89 * $s) (2.8 * $s)))
        $noteHead = New-Object System.Drawing.Drawing2D.GraphicsPath
        $noteHead.AddEllipse((-3.6 * $s), (-2.6 * $s), (7.2 * $s), (5.2 * $s))
        $turn = New-Object System.Drawing.Drawing2D.Matrix
        $turn.Translate((87.6 * $s), (36.2 * $s)); $turn.Rotate(-22)
        $noteHead.Transform($turn)
        $g.FillPath($lime, $noteHead)
        $g.FillRectangle($lime, 89.9 * $s, 22.0 * $s, 1.6 * $s, 14.0 * $s)
        $flag = New-Object System.Drawing.Drawing2D.GraphicsPath
        $flag.AddBezier(91.5 * $s, 22.0 * $s, 92.0 * $s, 25.0 * $s, 95.0 * $s, 25.5 * $s, 94.0 * $s, 30.0 * $s)
        $flag.AddBezier(94.0 * $s, 30.0 * $s, 93.8 * $s, 27.5 * $s, 92.5 * $s, 26.5 * $s, 91.5 * $s, 26.0 * $s)
        $flag.CloseFigure()
        $g.FillPath($lime, $flag)
    }
    $g.Dispose()
    return $bmp
}

function Draw-FromPicture([System.Drawing.Image]$source, [int]$size) {
    $bmp = New-Object System.Drawing.Bitmap $size, $size, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'; $g.InterpolationMode = 'HighQualityBicubic'; $g.PixelOffsetMode = 'HighQuality'
    $side = [Math]::Min($source.Width, $source.Height)
    $crop = New-Object System.Drawing.Rectangle ([int](($source.Width - $side) / 2)), ([int](($source.Height - $side) / 2)), $side, $side
    $g.DrawImage($source, (New-Object System.Drawing.Rectangle 0, 0, $size, $size), $crop, [System.Drawing.GraphicsUnit]::Pixel)
    $g.Dispose()
    return $bmp
}

$source = $null
# The Graxify logo (brand/logo.png, made from brand/logo-source.jpg) is the default picture.
if (-not $Image -and (Test-Path -LiteralPath (Join-Path $PSScriptRoot 'brand\logo.png'))) { $Image = Join-Path $PSScriptRoot 'brand\logo.png' }
if ($Image) {
    if (-not (Test-Path -LiteralPath $Image)) { throw "Picture not found: $Image" }
    $source = [System.Drawing.Image]::FromFile((Resolve-Path -LiteralPath $Image).Path)
}

# An .ico file holding one PNG image per size (supported by Windows Vista and later).
$images = foreach ($size in $sizes) {
    $bmp = if ($source) { Draw-FromPicture $source $size } else { Draw-Default $size }
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    , $ms.ToArray()
}
# The same picture as a big PNG, to upload as the app icon in the Discord Developer Portal.
$discordPng = Join-Path (Split-Path -Parent $Out) 'discord-icon.png'
$big = if ($source) { Draw-FromPicture $source 1024 } else { Draw-Default 1024 }
$big.Save($discordPng, [System.Drawing.Imaging.ImageFormat]::Png)
$big.Dispose()
if ($source) { $source.Dispose() }

$file = New-Object System.IO.MemoryStream
$writer = New-Object System.IO.BinaryWriter $file
$writer.Write([UInt16]0); $writer.Write([UInt16]1); $writer.Write([UInt16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $dim = if ($sizes[$i] -ge 256) { 0 } else { $sizes[$i] }
    $writer.Write([byte]$dim); $writer.Write([byte]$dim); $writer.Write([byte]0); $writer.Write([byte]0)
    $writer.Write([UInt16]1); $writer.Write([UInt16]32)
    $writer.Write([UInt32]$images[$i].Length); $writer.Write([UInt32]$offset)
    $offset += $images[$i].Length
}
foreach ($data in $images) { $writer.Write($data) }
$writer.Flush()
[System.IO.File]::WriteAllBytes($Out, $file.ToArray())
"Icon saved: $Out"
