# Draw the installer's 164:314 sidebar at double resolution for high-DPI displays.
param([Parameter(Mandatory)][string]$OutFile)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$image = [Drawing.Bitmap]::new(328,628,[Drawing.Imaging.PixelFormat]::Format24bppRgb)
$canvas = [Drawing.Graphics]::FromImage($image)
$sky = [Drawing.Drawing2D.LinearGradientBrush]::new(
    [Drawing.Point]::new(0,0), [Drawing.Point]::new(92,314),
    [Drawing.Color]::FromArgb(16,23,38), [Drawing.Color]::FromArgb(12,60,71))
$ring = [Drawing.Pen]::new([Drawing.Color]::FromArgb(57,107,239,218),0.65)
$icon = [Drawing.Icon]::new((Join-Path $PSScriptRoot '..\assets\orbit.ico'),256,256)
$font = [Drawing.Font]::new('Segoe UI',18,[Drawing.FontStyle]::Bold,[Drawing.GraphicsUnit]::Pixel)
try {
    $canvas.ScaleTransform(2,2)
    $canvas.SmoothingMode = [Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $canvas.InterpolationMode = [Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $canvas.FillRectangle($sky,0,0,164,314)
    $rng = [Random]::new(42)
    1..65 | ForEach-Object {
        $canvas.FillEllipse([Drawing.Brushes]::LightSlateGray,$rng.Next(164),$rng.Next(314),1,1)
    }
    foreach ($r in 92,104,127,162,185) {
        $canvas.DrawEllipse($ring, (82-$r), (141-$r), (2*$r), (2*$r))
    }
    $canvas.FillEllipse([Drawing.Brushes]::Aquamarine,32,45,6,6)
    $canvas.FillEllipse([Drawing.Brushes]::White,126,257,4,4)
    $canvas.DrawIcon($icon,[Drawing.Rectangle]::new(48,90,68,68))
    $width = $canvas.MeasureString('OrbitDesk',$font).Width
    $canvas.DrawString('OrbitDesk',$font,[Drawing.Brushes]::White,((164-$width)/2),168)
    $image.Save($OutFile,[Drawing.Imaging.ImageFormat]::Bmp)
} finally {
    $font.Dispose(); $icon.Dispose(); $ring.Dispose(); $sky.Dispose(); $canvas.Dispose(); $image.Dispose()
}
