# build/make-icon.ps1
# Generates assets/AudioBridge.ico (16/32/48/256 px, 32-bit BMP-in-ICO).
# Original AudioBridge branding: dark rounded tile with a cyan waveform motif.
# Run:  powershell -NoProfile -ExecutionPolicy Bypass -File build\make-icon.ps1

$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Drawing

$repoRoot = Split-Path $PSScriptRoot -Parent
$assetsDir = Join-Path $repoRoot "assets"
New-Item -ItemType Directory -Force -Path $assetsDir | Out-Null
$outPath = Join-Path $assetsDir "AudioBridge.ico"

function New-IconBitmap {
    param([int]$size)

    $bmp = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.Clear([System.Drawing.Color]::Transparent)

    # Rounded-rect background tile.
    $radius = [math]::Max(2.0, $size * 0.18)
    $rect = New-Object System.Drawing.Rectangle(0, 0, $size, $size)
    $d = $radius * 2
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $path.AddArc($rect.X, $rect.Y, $d, $d, 180, 90)
    $path.AddArc($rect.Right - $d, $rect.Y, $d, $d, 270, 90)
    $path.AddArc($rect.Right - $d, $rect.Bottom - $d, $d, $d, 0, 90)
    $path.AddArc($rect.X, $rect.Bottom - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    $bgBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 24, 28, 38))
    $g.FillPath($bgBrush, $path)
    $bgBrush.Dispose()
    $path.Dispose()

    # Waveform bars (the "audio bridge" motif).
    $barCount = 5
    $barWidth = [math]::Max(2, [int]($size * 0.10))
    $gap = [math]::Max(1, [int]($size * 0.06))
    $totalWidth = $barCount * $barWidth + ($barCount - 1) * $gap
    $startX = [int](($size - $totalWidth) / 2)
    $heights = @(0.35, 0.62, 0.90, 0.55, 0.30)
    $cyan = [System.Drawing.Color]::FromArgb(255, 34, 211, 238)
    $barBrush = New-Object System.Drawing.SolidBrush($cyan)
    for ($i = 0; $i -lt $barCount; $i++) {
        $h = [int]($size * $heights[$i])
        $x = $startX + $i * ($barWidth + $gap)
        $y = [int](($size - $h) / 2)
        $g.FillRectangle($barBrush, $x, $y, $barWidth, $h)
    }
    $barBrush.Dispose()

    $g.Dispose()
    return $bmp
}

function Get-IcoImage {
    param([System.Drawing.Bitmap]$bmp)

    $w = $bmp.Width
    $h = $bmp.Height
    $bmpData = $bmp.LockBits((New-Object System.Drawing.Rectangle(0, 0, $w, $h)), [System.Drawing.Imaging.ImageLockMode]::ReadOnly, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $pixels = New-Object byte[] ($w * $h * 4)
    [System.Runtime.InteropServices.Marshal]::Copy($bmpData.Scan0, $pixels, 0, $pixels.Length)
    $bmp.UnlockBits($bmpData)

    # ICO XOR bitmaps are stored bottom-up.
    $stride = $w * 4
    $flipped = New-Object byte[] $pixels.Length
    for ($y = 0; $y -lt $h; $y++) {
        [Array]::Copy($pixels, ($h - 1 - $y) * $stride, $flipped, $y * $stride, $stride)
    }

    # AND mask: rows padded to 32-bit boundaries, all zero (fully opaque via alpha).
    $maskRowBytes = [math]::Ceiling($w / 32.0) * 4
    $andMask = New-Object byte[] ($maskRowBytes * $h)

    # BITMAPINFOHEADER (40 bytes), height doubled per ICO convention.
    $bmi = New-Object byte[] 40
    [Array]::Copy([BitConverter]::GetBytes([int]40), 0, $bmi, 0, 4)
    [Array]::Copy([BitConverter]::GetBytes([int]$w), 0, $bmi, 4, 4)
    [Array]::Copy([BitConverter]::GetBytes([int]($h * 2)), 0, $bmi, 8, 4)
    [Array]::Copy([BitConverter]::GetBytes([uint16]1), 0, $bmi, 12, 2)
    [Array]::Copy([BitConverter]::GetBytes([uint16]32), 0, $bmi, 14, 2)

    $imageStream = New-Object System.IO.MemoryStream
    $imageStream.Write($bmi, 0, $bmi.Length)
    $imageStream.Write($flipped, 0, $flipped.Length)
    $imageStream.Write($andMask, 0, $andMask.Length)
    return $imageStream.ToArray()
}

$sizes = @(16, 32, 48, 256)
$entries = New-Object System.Collections.Generic.List[object]
$images = New-Object System.Collections.Generic.List[byte[]]
$offset = 6 + 16 * $sizes.Count

foreach ($s in $sizes) {
    $bmp = New-IconBitmap -size $s
    $data = Get-IcoImage -bmp $bmp
    $bmp.Dispose()
    $entries.Add(@($s, $data, $offset))
    $images.Add($data)
    $offset += $data.Length
}

$ms = New-Object System.IO.MemoryStream
$bw = New-Object System.IO.BinaryWriter($ms)
$bw.Write([uint16]0)                  # reserved
$bw.Write([uint16]1)                  # type: icon
$bw.Write([uint16]$sizes.Count)       # count
foreach ($e in $entries) {
    $s = [int]$e[0]
    $data = [byte[]]$e[1]
    $off = [int]$e[2]
    $bw.Write([byte]($(if ($s -ge 256) { 0 } else { $s })))  # width  (0 = 256)
    $bw.Write([byte]($(if ($s -ge 256) { 0 } else { $s })))  # height (0 = 256)
    $bw.Write([byte]0)                                     # color count
    $bw.Write([byte]0)                                     # reserved
    $bw.Write([uint16]1)                                   # color planes
    $bw.Write([uint16]32)                                  # bits per pixel
    $bw.Write([uint32]$data.Length)                        # image size
    $bw.Write([uint32]$off)                                # image offset
}
foreach ($img in $images) { $bw.Write($img) }
$bw.Flush()

[System.IO.File]::WriteAllBytes($outPath, $ms.ToArray())
$bw.Dispose()
Write-Host "Wrote $outPath ($(([System.IO.FileInfo]::new($outPath)).Length) bytes)"

# Also emit a 64x64 PNG for the WPF window icon (BitmapImage decodes PNG reliably).
$pngPath = Join-Path $assetsDir "AudioBridge.png"
$pngBmp = New-IconBitmap -size 64
$pngBmp.Save($pngPath, [System.Drawing.Imaging.ImageFormat]::Png)
$pngBmp.Dispose()
Write-Host "Wrote $pngPath"