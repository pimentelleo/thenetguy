#Requires -Version 5.1
<#
.SYNOPSIS
    Generates all Microsoft Store / MSIX visual PNG assets from src\TheNetGuy.App\Assets\app.ico.
#>
[CmdletBinding()]
param(
    [string]$IconPath = "",
    [string]$AssetsOutputDir = "",
    [string]$ListingOutputDir = ""
)

$ErrorActionPreference = "Stop"

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$repoRoot = (Resolve-Path (Join-Path $scriptDir "..\..")).Path

if ([string]::IsNullOrWhiteSpace($IconPath)) {
    $IconPath = Join-Path $repoRoot "src\TheNetGuy.App\Assets\app.ico"
}
if ([string]::IsNullOrWhiteSpace($AssetsOutputDir)) {
    $AssetsOutputDir = Join-Path $scriptDir "Assets"
}
if ([string]::IsNullOrWhiteSpace($ListingOutputDir)) {
    $ListingOutputDir = Join-Path $scriptDir "StoreListing"
}

if (-not (Test-Path $IconPath)) {
    throw "Source icon not found: $IconPath"
}

New-Item -ItemType Directory -Force -Path $AssetsOutputDir | Out-Null
New-Item -ItemType Directory -Force -Path $ListingOutputDir | Out-Null

Add-Type -AssemblyName System.Drawing

function Get-BestIconBitmap {
    param([string]$Path)

    $bytes = [System.IO.File]::ReadAllBytes($Path)
    $count = [BitConverter]::ToUInt16($bytes, 4)

    $bestSize = 0
    $bestOffset = 0
    $bestLength = 0

    for ($i = 0; $i -lt $count; $i++) {
        $entryOffset = 6 + ($i * 16)
        $w = [int]$bytes[$entryOffset]
        if ($w -eq 0) { $w = 256 }
        $h = [int]$bytes[$entryOffset + 1]
        if ($h -eq 0) { $h = 256 }
        $imgSize = [BitConverter]::ToInt32($bytes, $entryOffset + 8)
        $imgOffset = [BitConverter]::ToInt32($bytes, $entryOffset + 12)

        if ($w -ge $bestSize) {
            $bestSize = $w
            $bestOffset = $imgOffset
            $bestLength = $imgSize
        }
    }

    # Check if the largest frame is an embedded PNG (magic 89 50 4E 47)
    if ($bestLength -gt 8 -and
        $bytes[$bestOffset] -eq 0x89 -and
        $bytes[$bestOffset + 1] -eq 0x50 -and
        $bytes[$bestOffset + 2] -eq 0x4E -and
        $bytes[$bestOffset + 3] -eq 0x47) {
        $ms = New-Object System.IO.MemoryStream($bytes, $bestOffset, $bestLength)
        $img = [System.Drawing.Image]::FromStream($ms)
        $bmp = New-Object System.Drawing.Bitmap($img)
        $img.Dispose()
        $ms.Dispose()
        return $bmp
    }

    # Fallback: load via System.Drawing.Icon at 256x256
    $ico = New-Object System.Drawing.Icon($Path, 256, 256)
    $bmp = $ico.ToBitmap()
    $ico.Dispose()
    return $bmp
}

function Save-CenteredPng {
    param(
        [System.Drawing.Bitmap]$Source,
        [string]$OutputPath,
        [int]$CanvasWidth,
        [int]$CanvasHeight,
        [double]$IconFillRatio = 0.80
    )

    $bmp = New-Object System.Drawing.Bitmap($CanvasWidth, $CanvasHeight, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    try {
        $g.Clear([System.Drawing.Color]::Transparent)
        $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
        $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
        $g.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality

        $minDim = [Math]::Min($CanvasWidth, $CanvasHeight)
        $targetSize = [Math]::Max(1, [int][Math]::Round($minDim * $IconFillRatio))
        $x = [int][Math]::Floor(($CanvasWidth - $targetSize) / 2.0)
        $y = [int][Math]::Floor(($CanvasHeight - $targetSize) / 2.0)

        $rect = New-Object System.Drawing.Rectangle($x, $y, $targetSize, $targetSize)
        $g.DrawImage($Source, $rect)
    }
    finally {
        $g.Dispose()
    }

    $bmp.Save($OutputPath, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
}

$sourceBmp = Get-BestIconBitmap -Path $IconPath
try {
    Write-Host "Extracted source icon: $($sourceBmp.Width)x$($sourceBmp.Height)"

    $specs = @(
        # Store Logo
        @{ File = "StoreLogo.png"; W = 50; H = 50; Fill = 0.88 },
        @{ File = "StoreLogo.scale-200.png"; W = 100; H = 100; Fill = 0.88 },

        # App List / Taskbar (Square44x44)
        @{ File = "Square44x44Logo.png"; W = 44; H = 44; Fill = 0.88 },
        @{ File = "Square44x44Logo.scale-200.png"; W = 88; H = 88; Fill = 0.88 },
        @{ File = "Square44x44Logo.targetsize-16.png"; W = 16; H = 16; Fill = 0.94 },
        @{ File = "Square44x44Logo.targetsize-24.png"; W = 24; H = 24; Fill = 0.92 },
        @{ File = "Square44x44Logo.targetsize-32.png"; W = 32; H = 32; Fill = 0.92 },
        @{ File = "Square44x44Logo.targetsize-48.png"; W = 48; H = 48; Fill = 0.90 },
        @{ File = "Square44x44Logo.targetsize-256.png"; W = 256; H = 256; Fill = 0.88 },
        @{ File = "Square44x44Logo.altform-unplated_targetsize-16.png"; W = 16; H = 16; Fill = 0.94 },
        @{ File = "Square44x44Logo.altform-unplated_targetsize-24.png"; W = 24; H = 24; Fill = 0.92 },
        @{ File = "Square44x44Logo.altform-unplated_targetsize-32.png"; W = 32; H = 32; Fill = 0.92 },
        @{ File = "Square44x44Logo.altform-unplated_targetsize-48.png"; W = 48; H = 48; Fill = 0.90 },
        @{ File = "Square44x44Logo.altform-unplated_targetsize-256.png"; W = 256; H = 256; Fill = 0.88 },

        # Medium / Wide / Large Tiles
        @{ File = "Square150x150Logo.png"; W = 150; H = 150; Fill = 0.66 },
        @{ File = "Square150x150Logo.scale-200.png"; W = 300; H = 300; Fill = 0.66 },
        @{ File = "Wide310x150Logo.png"; W = 310; H = 150; Fill = 0.66 },
        @{ File = "Wide310x150Logo.scale-200.png"; W = 620; H = 300; Fill = 0.66 },
        @{ File = "Square310x310Logo.png"; W = 310; H = 310; Fill = 0.62 },

        # Splash Screen
        @{ File = "SplashScreen.png"; W = 620; H = 300; Fill = 0.62 }
    )

    foreach ($spec in $specs) {
        $outPath = Join-Path $AssetsOutputDir $spec.File
        Save-CenteredPng -Source $sourceBmp -OutputPath $outPath -CanvasWidth $spec.W -CanvasHeight $spec.H -IconFillRatio $spec.Fill
    }

    # Partner Center Store Listing 300x300 icon
    $listingIcon = Join-Path $ListingOutputDir "AppIcon_300x300.png"
    Save-CenteredPng -Source $sourceBmp -OutputPath $listingIcon -CanvasWidth 300 -CanvasHeight 300 -IconFillRatio 0.86

    Write-Host "Generated $($specs.Count) MSIX PNG assets in '$AssetsOutputDir' + listing icon '$listingIcon'."
}
finally {
    $sourceBmp.Dispose()
}
