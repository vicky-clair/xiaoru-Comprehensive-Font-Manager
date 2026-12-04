param(
    [Parameter(Mandatory = $true)]
    [string]$SourcePng,
    [Parameter(Mandatory = $true)]
    [string]$AssetsDir
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

if (-not (Test-Path $SourcePng)) {
    throw "Source PNG not found: $SourcePng"
}
New-Item -ItemType Directory -Force -Path $AssetsDir | Out-Null

function New-RoundedRectPath([float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $r * 2
    $path.AddArc($x, $y, $d, $d, 180, 90)
    $path.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $path.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $path.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    return $path
}

function Resize-SquareIcon([System.Drawing.Image]$src, [int]$size, [bool]$applyRoundedMask = $true) {
    $bmp = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.Clear([System.Drawing.Color]::Transparent)
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality

    if ($applyRoundedMask) {
        $pad = [float]([Math]::Max(0, [Math]::Round($size * 0.04)))
        $inner = [float]($size - $pad * 2)
        $radius = [float]($inner * 0.22)
        $clip = New-RoundedRectPath $pad $pad $inner $inner $radius
        $g.SetClip($clip)
        $g.DrawImage($src, [System.Drawing.RectangleF]::new($pad, $pad, $inner, $inner))
        $g.ResetClip()
        $clip.Dispose()
    } else {
        $g.DrawImage($src, 0, 0, $size, $size)
    }

    $g.Dispose()
    return $bmp
}

function Save-MultiResIco([System.Drawing.Image]$src, [string]$icoPath) {
    $sizes = @(16, 24, 32, 48, 64, 128, 256)
    $pngBlobs = @()

    foreach ($sz in $sizes) {
        $bmp = Resize-SquareIcon $src $sz $true
        $ms = New-Object System.IO.MemoryStream
        $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
        $pngBlobs += ,($sz, $ms.ToArray())
        $ms.Dispose()
        $bmp.Dispose()
    }

    $fs = [System.IO.File]::Create($icoPath)
    $bw = New-Object System.IO.BinaryWriter($fs)
    try {
        # ICONDIR header
        $bw.Write([UInt16]0)
        $bw.Write([UInt16]1)
        $bw.Write([UInt16]$pngBlobs.Count)

        $offset = 6 + $pngBlobs.Count * 16
        foreach ($entry in $pngBlobs) {
            $sz = $entry[0]
            $bytes = $entry[1]
            $dim = if ($sz -ge 256) { [byte]0 } else { [byte]$sz }
            $bw.Write($dim)         # Width
            $bw.Write($dim)         # Height
            $bw.Write([byte]0)      # ColorCount
            $bw.Write([byte]0)      # Reserved
            $bw.Write([UInt16]1)    # Planes
            $bw.Write([UInt16]32)   # BitCount
            $bw.Write([UInt32]$bytes.Length)
            $bw.Write([UInt32]$offset)
            $offset += $bytes.Length
        }

        foreach ($entry in $pngBlobs) {
            $bw.Write([byte[]]$entry[1])
        }
    }
    finally {
        $bw.Dispose()
        $fs.Dispose()
    }
}

function Save-CenteredBanner([System.Drawing.Image]$src, [int]$width, [int]$height, [int]$iconSize, [string]$outPath) {
    $bmp = New-Object System.Drawing.Bitmap($width, $height, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.Clear([System.Drawing.Color]::Transparent)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic

    $icon = Resize-SquareIcon $src $iconSize $true
    $x = [int](($width - $iconSize) / 2)
    $y = [int](($height - $iconSize) / 2)
    $g.DrawImage($icon, $x, $y, $iconSize, $iconSize)
    $icon.Dispose()
    $g.Dispose()

    $bmp.Save($outPath, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
}

$rawImg = [System.Drawing.Bitmap]::FromFile((Resolve-Path $SourcePng))
try {
    # Auto-detect the inner colored tile bounding box (trim white outer margin & faint drop shadow)
    $w = $rawImg.Width; $h = $rawImg.Height
    $midX = [int]($w / 2); $midY = [int]($h / 2)
    $minX = 0; $maxX = $w - 1; $minY = 0; $maxY = $h - 1

    for ($x = 0; $x -lt $midX; $x++) {
        $c = $rawImg.GetPixel($x, $midY)
        if ($c.R -lt 180 -and $c.B -gt 100) { $minX = $x; break }
    }
    for ($x = $w - 1; $x -gt $midX; $x--) {
        $c = $rawImg.GetPixel($x, $midY)
        if ($c.R -lt 180 -and $c.B -gt 100) { $maxX = $x; break }
    }
    for ($y = 0; $y -lt $midY; $y++) {
        $c = $rawImg.GetPixel($midX, $y)
        if ($c.R -lt 180 -and $c.B -gt 100) { $minY = $y; break }
    }
    for ($y = $h - 1; $y -gt $midY; $y--) {
        $c = $rawImg.GetPixel($midX, $y)
        if ($c.R -lt 180 -and $c.B -gt 100) { $maxY = $y; break }
    }

    # Inset by 2px to ensure zero white/gray fringe along the cropped border
    $cropRect = New-Object System.Drawing.Rectangle(($minX + 2), ($minY + 2), ($maxX - $minX - 4), ($maxY - $minY - 4))
    Write-Output "Detected icon tile bounds: X=$($cropRect.X) Y=$($cropRect.Y) W=$($cropRect.Width) H=$($cropRect.Height)"
    $master = $rawImg.Clone($cropRect, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)

    # Save crisp 1024x1024 transparent-corner master PNG
    $master1024 = Resize-SquareIcon $master 1024 $true
    $master1024.Save((Join-Path $AssetsDir "AppIcon_Master.png"), [System.Drawing.Imaging.ImageFormat]::Png)
    $master1024.Dispose()

    Save-MultiResIco $master (Join-Path $AssetsDir "AppIcon.ico")

    foreach ($pair in @(
        @("AppIcon_256.png", 256),
        @("StoreLogo.png", 50),
        @("Square44x44Logo.png", 44),
        @("Square150x150Logo.png", 150)
    )) {
        $bmp = Resize-SquareIcon $master $pair[1] $true
        $bmp.Save((Join-Path $AssetsDir $pair[0]), [System.Drawing.Imaging.ImageFormat]::Png)
        $bmp.Dispose()
    }

    Save-CenteredBanner $master 310 150 112 (Join-Path $AssetsDir "Wide310x150Logo.png")
    Save-CenteredBanner $master 620 300 180 (Join-Path $AssetsDir "SplashScreen.png")
    $master.Dispose()
    Write-Output "Generated AppIcon_Master.png, AppIcon.ico, and all WinUI/MSIX PNG assets in $AssetsDir"
}
finally {
    $rawImg.Dispose()
}
