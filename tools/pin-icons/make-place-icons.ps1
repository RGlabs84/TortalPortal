# make-place-icons.ps1 [-Out DIR] [-Sheet PNG]
# TortalPortal 1.7.0: eight "base and places" map icons (owner, 2026-12-04: "Base & places", "Match the 8 existing").
# Drawn with System.Drawing at 8x (384 px) and scaled to 48 x 48 RGBA, in the shipped icons' style: a white teardrop map pin
# with a soft grey edge, and a grey line drawing filled white inside its round head.
# Writes <name>.png into -Out (default: a preview folder beside this script, NOT the package) and a contact sheet that
# shows the eight shipped icons and the eight new ones side by side, enlarged and at real size, for the owner's approval.
# Windows PowerShell 5.1 (System.Drawing). ASCII only.
param([string]$Out = "", [string]$Sheet = "")
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$Here = $PSScriptRoot
if (-not $Out) { $Out = Join-Path $Here 'preview' }
if (-not $Sheet) { $Sheet = Join-Path $Out 'sheet.png' }
New-Item -ItemType Directory -Force $Out | Out-Null

$S = 8.0                      # 1 icon unit = 1 px at 48; drawn at 8x
$Big = [int](48 * $S)
$CX = 24.0; $CY = 21.0       # the pin head's centre, in 48-px units
$HeadR = 14.6                 # the head's radius (the shipped pins' head is ~29 px across)
$TipY = 43.6                  # the point
$M = 1.15                     # the motif's scale about the head's centre (drawn in units that stay inside radius ~9.5)
$Line = [System.Drawing.Color]::FromArgb(255, 66, 66, 66)
$Edge = [System.Drawing.Color]::FromArgb(255, 72, 72, 72)
$White = [System.Drawing.Color]::White

function P([double]$x, [double]$y) { [System.Drawing.PointF]::new([float](($CX + $x) * $S), [float](($CY + $y) * $S)) }

function New-Canvas {
    $b = [System.Drawing.Bitmap]::new($Big, $Big, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($b)
    $g.SmoothingMode = 'AntiAlias'; $g.PixelOffsetMode = 'HighQuality'; $g.Clear([System.Drawing.Color]::Transparent)
    return @($b, $g)
}

function Pen([double]$w, $c = $Line) {
    $p = [System.Drawing.Pen]::new($c, [float]($w * $S))
    $p.LineJoin = 'Round'; $p.StartCap = 'Round'; $p.EndCap = 'Round'
    return $p
}

# The pin: a round head and two tangents to the point, filled white, soft grey edge.
function Draw-Pin($g) {
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $TipY - $CY
    $a = [math]::Asin($HeadR / $d) * 180 / [math]::PI          # half-angle at the point
    $start = 90 + (90 - $a)                                      # where the left tangent leaves the circle (degrees, GDI+ clockwise from +x)
    $sweep = 360 - 2 * (90 - $a)
    $rect = [System.Drawing.RectangleF]::new([float](($CX - $HeadR) * $S), [float](($CY - $HeadR) * $S), [float](2 * $HeadR * $S), [float](2 * $HeadR * $S))
    $path.AddArc($rect, [float]$start, [float]$sweep)
    $path.AddLine($path.GetLastPoint(), (P 0 ($TipY - $CY)))
    $path.CloseFigure()
    $g.FillPath((New-Object System.Drawing.SolidBrush $White), $path)
    $g.DrawPath((Pen 1.0 $Edge), $path)
    # the inner ring the shipped round-headed pins have
    $r2 = $HeadR - 2.0
    $g.DrawEllipse((Pen 0.6 ([System.Drawing.Color]::FromArgb(255, 150, 150, 150))), [float](($CX - $r2) * $S), [float](($CY - $r2) * $S), [float](2 * $r2 * $S), [float](2 * $r2 * $S))
}

function Shape($g, [double[]]$pts, [double]$w = 1.0, [switch]$Open) {
    $arr = @(); for ($i = 0; $i -lt $pts.Length; $i += 2) { $arr += (P $pts[$i] $pts[$i + 1]) }
    if ($Open) { $g.DrawLines((Pen $w), [System.Drawing.PointF[]]$arr); return }
    $g.FillPolygon((New-Object System.Drawing.SolidBrush $White), [System.Drawing.PointF[]]$arr)
    $g.DrawPolygon((Pen $w), [System.Drawing.PointF[]]$arr)
}
function Seg($g, [double]$x1, [double]$y1, [double]$x2, [double]$y2, [double]$w = 1.0) { $g.DrawLine((Pen $w), (P $x1 $y1), (P $x2 $y2)) }
function Oval($g, [double]$x, [double]$y, [double]$rx, [double]$ry, [double]$w = 1.0, [switch]$NoFill) {
    $r = [System.Drawing.RectangleF]::new([float](($CX + $x - $rx) * $S), [float](($CY + $y - $ry) * $S), [float](2 * $rx * $S), [float](2 * $ry * $S))
    if (-not $NoFill) { $g.FillEllipse((New-Object System.Drawing.SolidBrush $White), $r) }
    $g.DrawEllipse((Pen $w), $r)
}
function Curve($g, [double[]]$pts, [double]$w = 1.0, [double]$tension = 0.5) {
    $arr = @(); for ($i = 0; $i -lt $pts.Length; $i += 2) { $arr += (P $pts[$i] $pts[$i + 1]) }
    $g.DrawCurve((Pen $w), [System.Drawing.PointF[]]$arr, [float]$tension)
}

# ---- the eight motifs, in head units: (0,0) is the head's centre, the drawing stays inside radius ~9.5 -------------------

$Motifs = [ordered]@{
    'home_longhouse' = {
        param($g)
        Shape $g @(-7, -0.5, 7, -0.5, 7, 6.5, -7, 6.5)                                   # walls
        Shape $g @(-8.8, 0, 0, -6.8, 8.8, 0)                                              # roof
        Seg $g 0 -6.8 2.2 -9.2 1.0; Seg $g 0 -6.8 -2.2 -9.2 1.0                           # crossed gable ends (the dragon heads)
        Seg $g -4.6 -2.2 4.6 -2.2 0.6; Seg $g -2.4 -4.1 2.4 -4.1 0.6                      # roof boards
        Shape $g @(-1.8, 6.5, -1.8, 3.0, 0, 1.8, 1.8, 3.0, 1.8, 6.5)                     # door
        Seg $g -5.2 2.2 -3.2 2.2 0.7; Seg $g 3.2 2.2 5.2 2.2 0.7                           # windows
    }
    'farm_wheat' = {
        param($g)
        Curve $g @(-4.6, 8.4, -2.0, 3.0, 0.6, -2.0, 1.8, -7.0) 1.1                        # the stalk
        Curve $g @(-2.6, 4.6, -5.8, 3.4, -7.6, 0.6) 0.9                                    # a leaf
        foreach ($k in 0..3) {
            $gx = -0.9 + 0.75 * $k; $gy = 2.2 - 2.3 * $k
            Oval $g ($gx - 1.45) $gy 1.15 1.75 0.8; Oval $g ($gx + 1.45) ($gy - 0.3) 1.15 1.75 0.8   # grains, a pair per step
        }
        Oval $g 2.0 -8.0 1.0 1.6 0.8                                                       # the top grain
        Seg $g 1.0 -8.4 3.2 -10.0 0.6; Seg $g 2.6 -7.0 4.8 -8.4 0.6                         # awns
        Seg $g -8.0 8.4 7.0 8.4 0.8                                                        # the field
    }
    'mine_pickaxe' = {
        param($g)
        Shape $g @(-8.5, 7.5, -7.2, 3.2, -4.0, 2.0, -1.2, 4.2, 0.6, 7.5) 0.9              # ore rocks
        Seg $g -5.6 4.6 -4.2 6.0 0.6; Oval $g -3.0 4.4 0.6 0.6 0.5
        Seg $g -3.8 6.8 6.2 -5.0 1.6                                                      # handle (thick)
        Seg $g -3.8 6.8 6.2 -5.0 0.6
        Shape $g @(0.6, -7.4, 4.2, -6.8, 7.0, -4.8, 8.6, -1.6, 7.9, -1.2, 5.9, -3.6, 3.6, -5.0, 0.9, -6.3) 0.9   # the head
    }
    'forge_anvil' = {
        param($g)
        Shape $g @(-8.6, 0.6, -3.4, -0.2, -3.4, -1.8, 7.4, -1.8, 7.4, 0.6, 4.2, 1.6, 2.8, 3.9, 5.6, 3.9, 5.6, 6.3, -4.6, 6.3, -4.6, 3.9, -1.8, 3.9, -2.8, 1.6, -5.2, 1.6) 1.0
        Seg $g -3.4 0.4 7.4 0.4 0.5                                                       # the face's edge
        Seg $g 1.0 -3.0 2.6 -6.8 0.8; Seg $g 3.4 -3.0 6.0 -6.0 0.8; Seg $g -1.4 -3.0 -2.6 -6.4 0.8   # sparks
    }
    'dock_boat' = {
        param($g)
        Shape $g @(0, -8.4, 0.6, -8.4, 0.6, 1.2, 0, 1.2) 0.8                              # mast
        Shape $g @(0.6, -7.8, 6.6, -2.4, 0.6, -0.4) 0.9                                    # sail
        Shape $g @(-7.6, 1.2, 7.0, 1.2, 4.6, 4.4, -5.4, 4.4) 1.0                           # hull
        Curve $g @(7.0, 1.2, 8.3, -1.0, 7.2, -2.6) 0.9                                    # the prow's curl
        Curve $g @(-7.6, 1.2, -8.6, -0.6, -7.8, -1.8) 0.9
        Curve $g @(-8.4, 6.8, -5.6, 5.6, -2.8, 6.8, 0, 5.6, 2.8, 6.8, 5.6, 5.6, 8.4, 6.8) 0.8   # waves
    }
    'trader_pouch' = {
        param($g)
        $path = New-Object System.Drawing.Drawing2D.GraphicsPath
        $path.AddBezier((P -2.0 -3.4), (P -7.8 -0.6), (P -8.2 7.2), (P 0 7.2))
        $path.AddBezier((P 0 7.2), (P 8.2 7.2), (P 7.8 -0.6), (P 2.0 -3.4))
        $path.CloseFigure()
        $g.FillPath((New-Object System.Drawing.SolidBrush $White), $path); $g.DrawPath((Pen 1.0), $path)
        Shape $g @(-2.0, -3.4, -4.2, -7.4, -0.4, -5.2, 0, -8.0, 0.4, -5.2, 4.2, -7.4, 2.0, -3.4) 0.9   # the gathered top
        Seg $g -3.0 -3.2 3.0 -3.2 1.0                                                     # the tie
        Oval $g 5.6 5.4 2.4 2.4 0.9                                                       # a coin
        Oval $g 5.6 5.4 1.2 1.2 0.5 -NoFill
        Curve $g @(-3.2, 2.6, 0, 1.4, 3.2, 2.6) 0.6                                       # a fold
    }
    'dungeon_crypt' = {
        param($g)
        $path = New-Object System.Drawing.Drawing2D.GraphicsPath
        $path.AddLine((P -7.0 7.0), (P -7.0 -0.4))
        $r = [System.Drawing.RectangleF]::new([float](($CX - 7.0) * $S), [float](($CY - 7.4) * $S), [float](14.0 * $S), [float](14.0 * $S))
        $path.AddArc($r, 180, 180)
        $path.AddLine((P 7.0 -0.4), (P 7.0 7.0)); $path.CloseFigure()
        $g.FillPath((New-Object System.Drawing.SolidBrush $White), $path); $g.DrawPath((Pen 1.0), $path)
        $inner = New-Object System.Drawing.Drawing2D.GraphicsPath
        $inner.AddLine((P -3.6 7.0), (P -3.6 0.6))
        $r2 = [System.Drawing.RectangleF]::new([float](($CX - 3.6) * $S), [float](($CY - 3.0) * $S), [float](7.2 * $S), [float](7.2 * $S))
        $inner.AddArc($r2, 180, 180)
        $inner.AddLine((P 3.6 0.6), (P 3.6 7.0)); $inner.CloseFigure()
        $g.FillPath((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 150, 150, 150))), $inner); $g.DrawPath((Pen 0.9), $inner)
        Seg $g -7.0 2.8 -3.6 2.8 0.5; Seg $g 3.6 2.8 7.0 2.8 0.5; Seg $g -5.4 -3.6 -3.4 -2.2 0.5; Seg $g 5.4 -3.6 3.4 -2.2 0.5
        Shape $g @(-0.9, -7.6, 0.9, -7.6, 0.6, -4.4, -0.6, -4.4) 0.6                        # keystone
        Seg $g -8.6 8.4 8.6 8.4 0.9                                                       # the step
    }
    'boss_altar' = {
        param($g)
        Shape $g @(-5.2, 2.4, 5.2, 2.4, 5.2, 7.6, -5.2, 7.6) 1.0                           # the block
        Shape $g @(-7.4, 0.8, 7.4, 0.8, 7.4, 2.4, -7.4, 2.4) 1.0                           # the slab
        Seg $g -2.4 4.2 -2.4 6.2 0.6; Seg $g 0 4.2 0 6.2 0.6; Seg $g 2.4 4.2 2.4 6.2 0.6    # carved lines
        $f = New-Object System.Drawing.Drawing2D.GraphicsPath                              # the offering's flame
        $f.AddBezier((P 0 -8.8), (P 1.8 -5.8), (P 4.6 -3.2), (P 3.0 0.4))
        $f.AddLine((P 3.0 0.4), (P -3.0 0.4))
        $f.AddBezier((P -3.0 0.4), (P -4.6 -2.6), (P -1.6 -4.4), (P 0 -8.8))
        $f.CloseFigure()
        $g.FillPath((New-Object System.Drawing.SolidBrush $White), $f); $g.DrawPath((Pen 1.0), $f)
        Curve $g @(0, -4.6, 1.6, -2.0, 0.6, 0.2, -1.0, -1.6, 0, -4.6) 0.6
    }
}

# ---- render, scale to 48, save ---------------------------------------------------------------------------------------------

$made = @()
foreach ($name in $Motifs.Keys) {
    $cv = New-Canvas; $bmp = $cv[0]; $g = $cv[1]
    Draw-Pin $g
    $g.TranslateTransform([float]($CX * $S), [float]($CY * $S)); $g.ScaleTransform([float]$M, [float]$M); $g.TranslateTransform([float](-$CX * $S), [float](-$CY * $S))
    & $Motifs[$name] $g
    $g.ResetTransform()
    $g.Dispose()
    $small = [System.Drawing.Bitmap]::new(48, 48, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $gs = [System.Drawing.Graphics]::FromImage($small)
    $gs.InterpolationMode = 'HighQualityBicubic'; $gs.PixelOffsetMode = 'HighQuality'; $gs.SmoothingMode = 'AntiAlias'
    $gs.Clear([System.Drawing.Color]::Transparent)
    $gs.DrawImage($bmp, 0, 0, 48, 48)
    $gs.Dispose(); $bmp.Dispose()
    $path = Join-Path $Out "$name.png"
    $small.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
    $small.Dispose()
    $made += $path
}

# ---- the approval sheet: shipped (top) and new (middle) at 6x on map brown, then all sixteen at real size -------------------

$shipped = @(Get-ChildItem (Join-Path $Here '..\..\HexiumDist\plugins\TortalPortalPins') -Filter *.png | Sort-Object Name | Where-Object { $Motifs.Keys -notcontains $_.BaseName })
$z = 5; $cell = 48 * $z + 12; $cols = 8
$h = $cell * 2 + 40 + 120
$sh = [System.Drawing.Bitmap]::new($cell * $cols, $h)
$g = [System.Drawing.Graphics]::FromImage($sh)
$g.Clear([System.Drawing.Color]::FromArgb(255, 92, 78, 60))
$g.InterpolationMode = 'NearestNeighbor'; $g.PixelOffsetMode = 'Half'
$font = [System.Drawing.Font]::new('Segoe UI', 11)
$brush = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 235, 225, 200))
$i = 0
foreach ($f in $shipped) { $b = New-Object System.Drawing.Bitmap $f.FullName; $g.DrawImage($b, $i * $cell + 6, 6, 48 * $z, 48 * $z); $b.Dispose(); $i++ }
$i = 0
foreach ($p in $made) { $b = New-Object System.Drawing.Bitmap $p; $g.DrawImage($b, $i * $cell + 6, $cell + 6, 48 * $z, 48 * $z); $g.DrawString([IO.Path]::GetFileNameWithoutExtension($p), $font, $brush, [float]($i * $cell + 8), [float]($cell * 2 + 4)); $b.Dispose(); $i++ }
$g.DrawString('top: the 8 shipped icons; middle: the 8 new ones; bottom: all 16 at real size (48 px)', $font, $brush, 8, [float]($cell * 2 + 26))
$x = 8
foreach ($p in @($shipped | ForEach-Object FullName) + $made) { $b = New-Object System.Drawing.Bitmap $p; $g.DrawImage($b, $x, $cell * 2 + 56, 48, 48); $b.Dispose(); $x += 56 }
$g.Dispose()
$sh.Save($Sheet, [System.Drawing.Imaging.ImageFormat]::Png)
$sh.Dispose()
Write-Output "wrote $($made.Count) icons to $Out; sheet $Sheet"
