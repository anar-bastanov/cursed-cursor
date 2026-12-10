# Generates all Cursed Cursor icons (multi-size .ico + logo .png) with GDI+.
# Run with Windows PowerShell:  powershell -ExecutionPolicy Bypass -File tools\make-icons.ps1 [-Preview <png>]
#
# The mark: a crystal ball in a thin round holder, with an arrow cursor inside the ball. Drawn in flat shapes with one
# shadow tone each, so it reads as a little 3D object at any size. When Cursed Cursor is off, only the ball changes:
# its color turns gray. The holder stays the same.
#
# The ball comes in the colors users can pick from (Settings > General > Appearance), violet by default. Each color
# gets its own folder, Assets\Icons\<Color>; the gray "off" icons are the same for all of them and sit in Assets\Icons.
#
# The cursor is symmetric about its own axis and tilted like a real one. Its tip and the end of its tail sit the same
# distance from the ball's center, on one line through it.
param([string]$Preview)
Add-Type -AssemblyName System.Drawing

$assets = Join-Path $PSScriptRoot '..\src\CursedCursor\Assets'
New-Item -ItemType Directory -Force $assets | Out-Null

function Color([int]$r, [int]$g, [int]$b) { [System.Drawing.Color]::FromArgb(255, $r, $g, $b) }
# The ball's colors: its face. The shadow side is the same hue, less saturated and darker (see Get-Shadow).
# The names match IconColor in the app; the first is the default, and the one the exe's own icon uses.
$palette = [ordered]@{
    Violet = Color 128 82 255
    Blue   = Color 51 136 255
    Teal   = Color 0 196 196
    Green  = Color 0 204 82
    Pink   = Color 255 122 204
    Red    = Color 242 48 48
}
$ballOff = (Color 142 142 152), (Color 112 112 124)
$holder = @{ Inside = (Color 179 107 37); Front = (Color 240 166 58) }

# ----- the mark, in units of the icon's size -----
$ballX = 0.5; $ballY = 0.49; $ballR = 0.41
$shadowShift = 0.085     # the lit part of the ball is a circle this far up and to the left; the rest is shadow
$cursorLength = 0.5
$tilt = 25               # the cursor's axis, degrees from vertical, tip up and to the left
# The holder: a thin ring around the bottom of the ball, seen from slightly above.
$ring = @{ Rx = 0.27; Top = 0.805; Bottom = 0.865; Ry = 0.05 }
$margin = 0.03           # the whole mark is then scaled up to fill the icon, leaving this much around it

# The cursor at unit length: tip at (0, 0), the end of its tail at (0, 1), symmetric about x = 0.
$cursorShape = @(@(0, 0), @(0.36, 0.60), @(0.11, 0.55), @(0.11, 1.0), @(-0.11, 1.0), @(-0.11, 0.55), @(-0.36, 0.60))

function New-PointF([double]$x, [double]$y, [double]$s) { New-Object System.Drawing.PointF(([float]($x * $s)), ([float]($y * $s))) }

function Get-CursorPath([double]$s) {
    $t = $tilt * [Math]::PI / 180
    $ax = [Math]::Sin($t); $ay = [Math]::Cos($t) # along the axis, tip to tail
    $nx = $ay; $ny = -$ax                       # across it
    $tipX = $ballX - $ax * $cursorLength / 2; $tipY = $ballY - $ay * $cursorLength / 2
    $pts = foreach ($q in $cursorShape) {
        $u = $q[0] * $cursorLength; $v = $q[1] * $cursorLength
        New-PointF ($tipX + $v * $ax + $u * $nx) ($tipY + $v * $ay + $u * $ny) $s
    }
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $path.AddPolygon([System.Drawing.PointF[]]$pts)
    return $path
}

function Get-Ellipse([double]$cx, [double]$cy, [double]$rx, [double]$ry, [double]$s) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $p.AddEllipse([float](($cx - $rx) * $s), [float](($cy - $ry) * $s), [float](2 * $rx * $s), [float](2 * $ry * $s))
    return $p
}

# The front of a cylinder: from the near half of its top ellipse down to the near half of its bottom one.
function Get-CylinderFront($c, [double]$s) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $x = ($ballX - $c.Rx) * $s; $w = 2 * $c.Rx * $s; $h = 2 * $c.Ry * $s
    $p.AddArc([float]$x, [float](($c.Top - $c.Ry) * $s), [float]$w, [float]$h, 180, -180)
    $p.AddArc([float]$x, [float](($c.Bottom - $c.Ry) * $s), [float]$w, [float]$h, 0, 180)
    $p.CloseFigure()
    return $p
}

# The ball's shadow side for a face color: the same hue, at 0.716 of its saturation and 0.825 of its lightness.
# (What the original violet, (128, 82, 255) with a (99, 56, 222) shadow, works out to, so every color shades alike.)
function Get-Shadow($c) {
    [double]$r = $c.R / 255; [double]$g = $c.G / 255; [double]$b = $c.B / 255 # (0 / 255 would be an int)
    $max = [Math]::Max($r, [Math]::Max($g, $b)); $min = [Math]::Min($r, [Math]::Min($g, $b))
    $l = ($max + $min) / 2; $d = $max - $min
    $h = 0; $sat = 0
    if ($d -gt 0) {
        $sat = if ($l -gt 0.5) { $d / (2 - $max - $min) } else { $d / ($max + $min) }
        $h = if ($max -eq $r) { (($g - $b) / $d) % 6 } elseif ($max -eq $g) { ($b - $r) / $d + 2 } else { ($r - $g) / $d + 4 }
        $h = ($h * 60 + 360) % 360
    }
    $sat *= 0.716; $l *= 0.825
    # Back from HSL to RGB.
    $ch = (1 - [Math]::Abs(2 * $l - 1)) * $sat
    $x = $ch * (1 - [Math]::Abs(($h / 60) % 2 - 1))
    $m = $l - $ch / 2
    $rgb = switch ([int][Math]::Floor($h / 60) % 6) {
        0 { $ch, $x, 0 } 1 { $x, $ch, 0 } 2 { 0, $ch, $x } 3 { 0, $x, $ch } 4 { $x, 0, $ch } default { $ch, 0, $x }
    }
    Color ([int][Math]::Round(($rgb[0] + $m) * 255)) ([int][Math]::Round(($rgb[1] + $m) * 255)) ([int][Math]::Round(($rgb[2] + $m) * 255))
}

# A color $t of the way from $a to $b.
function Mix($a, $b, [double]$t) {
    [System.Drawing.Color]::FromArgb(255, [int]($a.R + ($b.R - $a.R) * $t), [int]($a.G + ($b.G - $a.G) * $t), [int]($a.B + ($b.B - $a.B) * $t))
}

function Fill($g, $color, $path) { $g.FillPath((New-Object System.Drawing.SolidBrush($color)), $path) }

# Drawn 8 times larger and scaled down, which smooths every edge (GDI+ doesn't smooth the clipped shadow edge).
function New-IconBitmap([int]$size, [double]$off) {
    $big = New-MarkBitmap ($size * 8) $off
    $bmp = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.InterpolationMode = 'HighQualityBicubic'
    $g.PixelOffsetMode = 'HighQuality'
    $g.CompositingMode = 'SourceCopy'
    $g.DrawImage($big, 0, 0, $size, $size)
    $g.Dispose()
    $big.Dispose()
    return $bmp
}

function New-MarkBitmap([int]$size, [double]$off) {
    $bmp = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.PixelOffsetMode = 'HighQuality'
    $g.Clear([System.Drawing.Color]::Transparent)
    $s = [double]$size

    # Fill the icon: scale the mark about the middle of its outline (ball top to ring bottom, and its widest part),
    # so its longer side ends $margin from the icon's edges.
    $top = $ballY - $ballR; $bottom = $ring.Bottom + $ring.Ry
    $extent = [Math]::Max($bottom - $top, 2 * [Math]::Max($ballR, $ring.Rx))
    $k = [float]((1 - 2 * $margin) / $extent)
    $g.TranslateTransform([float]($s / 2), [float]($s / 2))
    $g.ScaleTransform($k, $k)
    $g.TranslateTransform([float](-$ballX * $s), [float](-($top + $bottom) / 2 * $s))

    # The inside of the ring (seen over its far rim), then the ball, then the ring's front over the ball.
    Fill $g $holder.Inside (Get-Ellipse $ballX $ring.Top $ring.Rx $ring.Ry $s)

    $ballOn = $script:face, (Get-Shadow $script:face)
    $colors = (Mix $ballOn[0] $ballOff[0] $off), (Mix $ballOn[1] $ballOff[1] $off)
    Fill $g $colors[1] (Get-Ellipse $ballX $ballY $ballR $ballR $s)
    $lit = New-Object System.Drawing.Region((Get-Ellipse $ballX $ballY $ballR $ballR $s))
    $lit.Intersect((Get-Ellipse ($ballX - $shadowShift) ($ballY - $shadowShift) $ballR $ballR $s))
    $g.FillRegion((New-Object System.Drawing.SolidBrush($colors[0])), $lit)

    Fill $g $holder.Front (Get-CylinderFront $ring $s)

    $cursor = Get-CursorPath $s
    $round = New-Object System.Drawing.Pen([System.Drawing.Color]::White, [float](0.02 * $s))
    $round.LineJoin = 'Round' # softens the corners
    $g.FillPath([System.Drawing.Brushes]::White, $cursor)
    $g.DrawPath($round, $cursor)

    $g.Dispose()
    return $bmp
}

function Save-Ico([string]$path, [int[]]$sizes, [double]$off) {
    $images = foreach ($sz in $sizes) {
        $bmp = New-IconBitmap $sz $off
        $ms = New-Object System.IO.MemoryStream
        $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
        $bmp.Dispose()
        , @($sz, $ms.ToArray())
    }
    $fs = [System.IO.File]::Create($path)
    $w = New-Object System.IO.BinaryWriter($fs)
    $w.Write([UInt16]0); $w.Write([UInt16]1); $w.Write([UInt16]$images.Count)
    $offset = 6 + 16 * $images.Count
    foreach ($img in $images) {
        $sz = $img[0]; $data = $img[1]
        $dim = if ($sz -ge 256) { 0 } else { $sz }
        $w.Write([byte]$dim); $w.Write([byte]$dim); $w.Write([byte]0); $w.Write([byte]0)
        $w.Write([UInt16]1); $w.Write([UInt16]32)
        $w.Write([UInt32]$data.Length); $w.Write([UInt32]$offset)
        $offset += $data.Length
    }
    foreach ($img in $images) { $w.Write([byte[]]$img[1]) }
    $w.Dispose()
    Write-Host "wrote $path"
}

$fadeSteps = 5 # the steps in between on and off, for the tray icon's fade (TrayHost plays them)

if ($Preview) {
    # One row per color: real pixels at a few sizes (small ones tripled without smoothing), from on through the fade to
    # off, on a dark and a light background.
    $sizes = 16, 24, 32
    $rowH = 110
    $sheet = [System.Drawing.Bitmap]::new(1500, $rowH * $palette.Count * 2)
    $sg = [System.Drawing.Graphics]::FromImage($sheet)
    $sg.InterpolationMode = 'NearestNeighbor'
    $half = $rowH * $palette.Count
    $sg.FillRectangle((New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 32, 32, 36))), 0, 0, 1500, $half)
    $sg.FillRectangle((New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 238, 238, 242))), 0, $half, 1500, $half)
    foreach ($band in 0, 1) {
        $y = $band * $half
        foreach ($name in $palette.Keys) {
            $script:face = $palette[$name]
            $x = 16
            foreach ($sz in $sizes) {
                foreach ($i in 0, 2, 4, 6) {
                    $bmp = New-IconBitmap $sz ($i / ($fadeSteps + 1))
                    $sg.DrawImage($bmp, $x, $y + ($rowH - $sz * 3) / 2, $sz * 3, $sz * 3)
                    $bmp.Dispose()
                    $x += $sz * 3 + 8
                }
                $x += 24
            }
            $bmp = New-IconBitmap 96 0
            $sg.DrawImage($bmp, $x, $y + 7, 96, 96); $bmp.Dispose()
            $y += $rowH
        }
    }
    $sheet.Save($Preview)
    Write-Host "wrote preview $Preview"
    return
}

$appSizes  = 16, 20, 24, 32, 40, 48, 64, 96, 128, 256
$traySizes = 16, 20, 24, 32, 40, 48, 64

function Save-Png([string]$path, [double]$off) {
    $logo = New-IconBitmap 256 $off
    $logo.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
    $logo.Dispose()
    Write-Host "wrote $path"
}

# The exe's own icon, which Explorer, shortcuts and pinned taskbar buttons show. It's built into the exe, so it can't
# follow the color setting and uses the default color.
$script:face = $palette[0]
Save-Ico (Join-Path $assets 'AppIcon.ico') $appSizes 0

# Off, the same for every color: the tray icon and the logo in the settings.
$icons = Join-Path $assets 'Icons'
New-Item -ItemType Directory -Force $icons | Out-Null
Save-Ico (Join-Path $icons 'TrayOff.ico') $traySizes 1
Save-Png (Join-Path $icons 'LogoOff.png') 1

# Each color: the settings window's icon (title bar, taskbar button, Alt+Tab), the tray icon with its fade steps
# toward off, and the logo.
foreach ($name in $palette.Keys) {
    $script:face = $palette[$name]
    $dir = Join-Path $icons $name
    New-Item -ItemType Directory -Force $dir | Out-Null
    Save-Ico (Join-Path $dir 'Window.ico') $appSizes 0
    Save-Ico (Join-Path $dir 'TrayOn.ico') $traySizes 0
    for ($i = 1; $i -le $fadeSteps; $i++) {
        Save-Ico (Join-Path $dir "TrayFade$i.ico") $traySizes ($i / ($fadeSteps + 1))
    }
    Save-Png (Join-Path $dir 'Logo.png') 0
}
