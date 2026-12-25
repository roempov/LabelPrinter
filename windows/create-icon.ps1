$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

function New-RoundedPath([float]$x, [float]$y, [float]$width, [float]$height, [float]$radius) {
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $diameter = $radius * 2
    $path.AddArc($x, $y, $diameter, $diameter, 180, 90)
    $path.AddArc(($x + $width - $diameter), $y, $diameter, $diameter, 270, 90)
    $path.AddArc(($x + $width - $diameter), ($y + $height - $diameter), $diameter, $diameter, 0, 90)
    $path.AddArc($x, ($y + $height - $diameter), $diameter, $diameter, 90, 90)
    $path.CloseFigure()
    return $path
}

function Fill-RoundedRect($graphics, $brush, [float]$x, [float]$y, [float]$width, [float]$height, [float]$radius) {
    $path = New-RoundedPath $x $y $width $height $radius
    try { $graphics.FillPath($brush, $path) } finally { $path.Dispose() }
}

function New-IconArtwork {
    $bitmap = New-Object System.Drawing.Bitmap 1024, 1024, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    $brushes = @()
    try {
        $graphics.Clear([System.Drawing.Color]::Transparent)
        $graphics.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $graphics.ScaleTransform(4, 4)
        $tile = New-RoundedPath 8 8 240 240 48
        try {
            $gradient = New-Object System.Drawing.Drawing2D.LinearGradientBrush ([System.Drawing.RectangleF]::new(8, 8, 240, 240)), ([System.Drawing.ColorTranslator]::FromHtml('#27876b')), ([System.Drawing.ColorTranslator]::FromHtml('#124b3a')), 90
            try { $graphics.FillPath($gradient, $tile) } finally { $gradient.Dispose() }
        } finally { $tile.Dispose() }

        $paper = New-Object System.Drawing.SolidBrush ([System.Drawing.ColorTranslator]::FromHtml('#f6fbf5'))
        $body = New-Object System.Drawing.SolidBrush ([System.Drawing.ColorTranslator]::FromHtml('#ffffff'))
        $dark = New-Object System.Drawing.SolidBrush ([System.Drawing.ColorTranslator]::FromHtml('#164d3c'))
        $accent = New-Object System.Drawing.SolidBrush ([System.Drawing.ColorTranslator]::FromHtml('#63a889'))
        $shadow = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(42, 8, 44, 32))
        $brushes = @($paper, $body, $dark, $accent, $shadow)
        Fill-RoundedRect $graphics $shadow 40 96 176 91 20
        Fill-RoundedRect $graphics $paper 75 43 106 77 8
        Fill-RoundedRect $graphics $accent 89 61 78 6 3
        Fill-RoundedRect $graphics $accent 89 73 55 6 3
        Fill-RoundedRect $graphics $body 40 91 176 90 20
        Fill-RoundedRect $graphics $dark 61 139 134 28 8
        Fill-RoundedRect $graphics $paper 75 148 106 62 6
        Fill-RoundedRect $graphics $accent 89 165 78 6 3
        Fill-RoundedRect $graphics $accent 89 179 56 6 3
        $graphics.FillEllipse($accent, 183, 108, 13, 13)
        return $bitmap
    } catch {
        $bitmap.Dispose()
        throw
    } finally {
        foreach ($brush in $brushes) { $brush.Dispose() }
        $graphics.Dispose()
    }
}

$artwork = New-IconArtwork
$entries = @()
try {
    foreach ($size in @(16, 24, 32, 48, 64, 128, 256)) {
        $image = New-Object System.Drawing.Bitmap $size, $size, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
        $graphics = [System.Drawing.Graphics]::FromImage($image)
        $stream = New-Object System.IO.MemoryStream
        try {
            $graphics.CompositingMode = [System.Drawing.Drawing2D.CompositingMode]::SourceCopy
            $graphics.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
            $graphics.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
            $graphics.DrawImage($artwork, 0, 0, $size, $size)
            $image.Save($stream, [System.Drawing.Imaging.ImageFormat]::Png)
            $entries += @{ Size = $size; Data = $stream.ToArray() }
        } finally {
            $stream.Dispose(); $graphics.Dispose(); $image.Dispose()
        }
    }
} finally { $artwork.Dispose() }

$preview = Join-Path $PSScriptRoot 'LabelPrinter.png'
[System.IO.File]::WriteAllBytes($preview, [byte[]]$entries[$entries.Count - 1].Data)
$output = Join-Path $PSScriptRoot 'LabelPrinter.ico'
$file = [System.IO.File]::Create($output)
$writer = New-Object System.IO.BinaryWriter $file
try {
    $writer.Write([uint16]0); $writer.Write([uint16]1); $writer.Write([uint16]$entries.Count)
    $offset = 6 + 16 * $entries.Count
    foreach ($entry in $entries) {
        $dimension = if ($entry.Size -eq 256) { 0 } else { $entry.Size }
        $writer.Write([byte]$dimension); $writer.Write([byte]$dimension)
        $writer.Write([byte]0); $writer.Write([byte]0)
        $writer.Write([uint16]1); $writer.Write([uint16]32)
        $writer.Write([uint32]$entry.Data.Length); $writer.Write([uint32]$offset)
        $offset += $entry.Data.Length
    }
    foreach ($entry in $entries) { $writer.Write([byte[]]$entry.Data) }
} finally { $writer.Dispose(); $file.Dispose() }
Write-Output "Created $output"
