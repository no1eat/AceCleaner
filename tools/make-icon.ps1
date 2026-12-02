# 生成 AceCleaner 应用图标（多尺寸 PNG-in-ICO）
# 用法: powershell -ExecutionPolicy Bypass -File tools\make-icon.ps1

Add-Type -AssemblyName System.Drawing

$outIco = Join-Path $PSScriptRoot '..\src\AceCleaner\app.ico'
$outIco = [System.IO.Path]::GetFullPath($outIco)

function New-RoundedRectPath {
    param([float]$x, [float]$y, [float]$w, [float]$h, [float]$r)
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $r * 2
    $p.AddArc($x, $y, $d, $d, 180, 90)
    $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure()
    return $p
}

function New-ShieldPath {
    param([float]$s)   # s = 画布尺寸
    $u = $s / 256.0
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $p.StartFigure()
    $p.AddLine(128*$u, 34*$u, 198*$u, 62*$u)
    $p.AddLine(198*$u, 62*$u, 198*$u, 138*$u)
    $p.AddBezier(198*$u, 138*$u, 198*$u, 188*$u, 168*$u, 214*$u, 128*$u, 230*$u)
    $p.AddBezier(128*$u, 230*$u, 88*$u, 214*$u, 58*$u, 188*$u, 58*$u, 138*$u)
    $p.AddLine(58*$u, 138*$u, 58*$u, 62*$u)
    $p.CloseFigure()
    return $p
}

function New-IconBitmap {
    param([int]$size)

    $bmp = New-Object System.Drawing.Bitmap -ArgumentList $size, $size
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode     = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.PixelOffsetMode   = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)

    $u = $size / 256.0

    # ── 背景：深蓝圆角方块 + 渐变 ──
    $bg = New-RoundedRectPath (2*$u) (2*$u) (252*$u) (252*$u) (52*$u)
    $brush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        (New-Object System.Drawing.Point 0, 0),
        (New-Object System.Drawing.Point $size, $size),
        [System.Drawing.Color]::FromArgb(255, 30, 58, 138),
        [System.Drawing.Color]::FromArgb(255, 37, 99, 235))
    $g.FillPath($brush, $bg)
    $brush.Dispose()

    # 顶部高光
    $hlPath = New-RoundedRectPath (2*$u) (2*$u) (252*$u) (120*$u) (52*$u)
    $hl = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(26, 255, 255, 255))
    $g.FillPath($hl, $hlPath)
    $hl.Dispose(); $hlPath.Dispose()

    # ── 盾牌 ──
    $shield = New-ShieldPath $size
    $sb = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        (New-Object System.Drawing.Point 0, (34*$u)),
        (New-Object System.Drawing.Point 0, (230*$u)),
        [System.Drawing.Color]::FromArgb(255, 255, 255, 255),
        [System.Drawing.Color]::FromArgb(255, 224, 236, 255))
    $g.FillPath($sb, $shield)
    $sb.Dispose()

    $pen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(255, 255, 255, 255), (5*$u))
    $pen.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round
    $g.DrawPath($pen, $shield)
    $pen.Dispose()

    # ── 红色禁止斜杠（裁剪在盾牌内）──
    $g.SetClip($shield)
    $slash = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(255, 220, 38, 38), (22*$u))
    $slash.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $slash.EndCap   = [System.Drawing.Drawing2D.LineCap]::Round
    $g.DrawLine($slash, (80*$u), (82*$u), (176*$u), (178*$u))
    $slash.Dispose()
    $g.ResetClip()

    # 小尺寸下补一圈描边增强辨识度
    if ($size -le 48) {
        $edge = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(60, 255, 255, 255), (2*$u))
        $g.DrawPath($edge, $shield)
        $edge.Dispose()
    }

    $shield.Dispose()
    $g.Dispose()
    return $bmp
}

# ── 生成各尺寸 PNG ──
$sizes = @(16, 24, 32, 48, 64, 128, 256)
$pngs = @()
foreach ($s in $sizes) {
    $bmp = New-IconBitmap $s
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $pngs += , @{ Size = $s; Bytes = $ms.ToArray() }
    $ms.Dispose()
    $bmp.Dispose()
}

# ── 写 ICO ──
$fs = [System.IO.File]::Create($outIco)
$bw = New-Object System.IO.BinaryWriter($fs)

$bw.Write([UInt16]0)              # reserved
$bw.Write([UInt16]1)              # type = icon
$bw.Write([UInt16]$pngs.Count)    # count

$offset = 6 + 16 * $pngs.Count
foreach ($p in $pngs) {
    $dim = if ($p.Size -ge 256) { 0 } else { $p.Size }
    $bw.Write([Byte]$dim)         # width
    $bw.Write([Byte]$dim)         # height
    $bw.Write([Byte]0)            # color count
    $bw.Write([Byte]0)            # reserved
    $bw.Write([UInt16]1)          # planes
    $bw.Write([UInt16]32)         # bpp
    $bw.Write([UInt32]$p.Bytes.Length)
    $bw.Write([UInt32]$offset)
    $offset += $p.Bytes.Length
}
foreach ($p in $pngs) { $bw.Write($p.Bytes) }

$bw.Flush(); $bw.Close(); $fs.Close()

"ICO written: $outIco"
"Size: {0} bytes, {1} images" -f (Get-Item $outIco).Length, $pngs.Count
