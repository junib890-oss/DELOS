Add-Type -AssemblyName System.Drawing

function New-GalaxyIcon([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap($size, $size)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic

    $rect = New-Object System.Drawing.Rectangle(0, 0, $size, $size)
    $br = New-Object System.Drawing.Drawing2D.LinearGradientBrush($rect, [System.Drawing.Color]::FromArgb(255, 28, 16, 56), [System.Drawing.Color]::FromArgb(255, 5, 3, 12), 60)
    $g.FillRectangle($br, $rect)
    $br.Dispose()

    # nebula
    $neb = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(70, 120, 50, 220))
    $g.FillEllipse($neb, -$size*0.15, -$size*0.1, $size*0.9, $size*0.7)
    $neb2 = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(55, 30, 190, 220))
    $g.FillEllipse($neb2, $size*0.45, $size*0.35, $size*0.8, $size*0.6)
    $neb.Dispose(); $neb2.Dispose()

    # stars
    $rnd = New-Object System.Random(7)
    for ($i = 0; $i -lt 26; $i++) {
        $x = $rnd.NextDouble() * $size
        $y = $rnd.NextDouble() * $size
        $r = [Math]::Max(0.5, $rnd.NextDouble() * ($size / 90.0))
        $sb = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(90 + $rnd.Next(140), 240, 240, 255))
        $g.FillEllipse($sb, $x, $y, $r, $r)
        $sb.Dispose()
    }

    # orbit rings
    $c1 = [System.Drawing.Color]::FromArgb(255, 150, 100, 255)
    $c2 = [System.Drawing.Color]::FromArgb(255, 70, 225, 245)
    $penBr = New-Object System.Drawing.Drawing2D.LinearGradientBrush($rect, $c1, $c2, 20)
    $pen = New-Object System.Drawing.Pen($penBr, [Math]::Max(1.5, $size / 52.0))
    $cx = $size / 2.0; $cy = $size / 2.0
    $g.DrawEllipse($pen, $cx - $size*0.34, $cy - $size*0.22, $size*0.68, $size*0.44)
    $pen.Dispose()
    $pen2 = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(190, 120, 235, 255), [Math]::Max(1.0, $size / 90.0))
    $g.DrawEllipse($pen2, $cx - $size*0.20, $cy - $size*0.31, $size*0.40, $size*0.62)
    $pen2.Dispose()

    # core glow
    $glow = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(110, 170, 140, 255))
    $g.FillEllipse($glow, $cx - $size*0.13, $cy - $size*0.13, $size*0.26, $size*0.26)
    $glow.Dispose()
    $core = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(245, 245, 240, 255))
    $g.FillEllipse($core, $cx - $size*0.055, $cy - $size*0.055, $size*0.11, $size*0.11)
    $core.Dispose()

    # planet
    $planet = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 253, 225, 150))
    $g.FillEllipse($planet, $cx + $size*0.27, $cy - $size*0.15, [Math]::Max(2.0, $size*0.075), [Math]::Max(2.0, $size*0.075))
    $planet.Dispose()

    $g.Dispose()
    return $bmp
}

$sizes = @(256, 64, 48, 32, 16)
$images = @()
foreach ($s in $sizes) {
    $bmp = New-GalaxyIcon $s
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    $images += ,$ms.ToArray()
}

$out = Join-Path $PSScriptRoot '..\delos.ico'
$fs = [System.IO.File]::Create($out)
$bw = New-Object System.IO.BinaryWriter($fs)
$bw.Write([UInt16]0)
$bw.Write([UInt16]1)
$bw.Write([UInt16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]
    $bw.Write([Byte]($(if ($s -ge 256) { 0 } else { $s })))
    $bw.Write([Byte]($(if ($s -ge 256) { 0 } else { $s })))
    $bw.Write([Byte]0)
    $bw.Write([Byte]0)
    $bw.Write([UInt16]1)
    $bw.Write([UInt16]32)
    $bw.Write([UInt32]$images[$i].Length)
    $bw.Write([UInt32]$offset)
    $offset += $images[$i].Length
}
foreach ($img in $images) { $bw.Write($img) }
$bw.Close()
$fs.Close()
Write-Output "wrote $out"
