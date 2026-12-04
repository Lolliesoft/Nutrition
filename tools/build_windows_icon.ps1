param(
    [string] $OutputPath = (Join-Path $PSScriptRoot '../src/NutritionDiary.Wpf/Assets/caloriecontext.ico')
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName WindowsBase, PresentationCore

$plum = [Windows.Media.SolidColorBrush]::new([Windows.Media.Color]::FromRgb(127, 46, 79))
$ivory = [Windows.Media.SolidColorBrush]::new([Windows.Media.Color]::FromRgb(254, 246, 236))
$tile = [Windows.Rect]::new(0, 0, 64, 64)

$heartLeaf = [Windows.Media.Geometry]::Parse(@'
M 32,16.5
C 28.5,12 24.2,9.5 19.2,9.5
C 11.1,9.5 5,15.8 5,24.5
C 5,34.8 13,44.7 31.25,58.25
C 31,48.1 34,41.8 40.4,35.65
C 43.4,32.8 47.8,30.1 50,26.4
C 46.3,30.5 43.4,31.5 39.4,34.45
C 34.2,38.25 31.2,43 29.2,51.35
C 26,47.1 25.6,42.8 26.8,38.1
C 28.7,30.65 33.7,26.05 40.1,23.5
C 46.8,20.8 51.6,19 53.8,16.75
C 56.5,22.9 56.5,29.8 53.9,36
C 51,43.2 46.8,46.3 41.4,49.4
C 37.3,51.8 34.6,54.5 32.9,58.35
C 36.3,55 40.1,53.3 44.1,51.3
C 52.8,47 59.25,39 59.25,26.25
C 59.25,16.5 53.1,9.5 44.7,9.5
C 39.65,9.5 35.25,12 32,16.5 Z
'@)

# Give the leaf vein and the heart's right edge more room in the small title-bar frames.
$smallHeartLeaf = [Windows.Media.Geometry]::Parse(@'
M 32,16
C 28,11 24,9 19,9
C 11,9 5,15 5,24
C 5,34.5 14,45.5 31.8,58
C 32,49.3 36,42 42.3,36.4
C 45.6,33 50,31 52,26.9
C 47.5,29.4 43.2,30.7 38.8,34.1
C 33.2,38.5 30.1,44.1 28.1,49.8
C 24.6,46 23.6,41.5 25,36.4
C 27,29.5 33.1,24.5 40.5,21.8
C 45.8,19.8 50.6,18.4 53,16.2
C 54.8,21.2 55,27.5 53.1,33.4
C 50.7,40.8 46.2,44 40.9,47.6
C 37,50.2 34.7,54 34.2,58
C 37.5,55 40.5,53.4 45,51
C 53.4,46 59.25,38.8 59.25,26.4
C 59.25,16.4 53.2,9 44.7,9
C 39.6,9 35,11.5 32,16 Z
'@)

$sizes = 16, 20, 24, 28, 30, 32, 36, 40, 48, 60, 64, 72, 80, 96, 128, 256
$frames = foreach ($size in $sizes) {
    $mark = if ($size -le 24) { $smallHeartLeaf } else { $heartLeaf }
    $visual = [Windows.Media.DrawingVisual]::new()
    $drawing = $visual.RenderOpen()
    try {
        $scale = $size / 64.0
        $drawing.PushTransform([Windows.Media.ScaleTransform]::new($scale, $scale))
        $drawing.DrawRoundedRectangle($plum, $null, $tile, 16, 16)
        $drawing.DrawGeometry($ivory, $null, $mark)
        $drawing.Pop()
    }
    finally { $drawing.Close() }

    $bitmap = [Windows.Media.Imaging.RenderTargetBitmap]::new($size, $size, 96, 96, [Windows.Media.PixelFormats]::Pbgra32)
    $bitmap.Render($visual)
    $encoder = [Windows.Media.Imaging.PngBitmapEncoder]::new()
    $encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bitmap))
    $png = [IO.MemoryStream]::new()
    try {
        $encoder.Save($png)
        [pscustomobject]@{ Size = $size; Bytes = $png.ToArray() }
    }
    finally { $png.Dispose() }
}

$ico = [IO.MemoryStream]::new()
$writer = [IO.BinaryWriter]::new($ico)
try {
    $writer.Write([uint16]0)
    $writer.Write([uint16]1)
    $writer.Write([uint16]$frames.Count)
    $offset = 6 + 16 * $frames.Count
    foreach ($frame in $frames) {
        $dimension = [byte]($frame.Size % 256)
        $writer.Write($dimension)
        $writer.Write($dimension)
        $writer.Write([byte]0)
        $writer.Write([byte]0)
        $writer.Write([uint16]1)
        $writer.Write([uint16]32)
        $writer.Write([uint32]$frame.Bytes.Length)
        $writer.Write([uint32]$offset)
        $offset += $frame.Bytes.Length
    }
    foreach ($frame in $frames) { $writer.Write([byte[]]$frame.Bytes) }
    $output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputPath)
    $temporary = $output + '.' + [Guid]::NewGuid().ToString('N') + '.tmp'
    try {
        [IO.File]::WriteAllBytes($temporary, $ico.ToArray())
        [IO.File]::Move($temporary, $output, $true)
    }
    finally { [IO.File]::Delete($temporary) }
    Get-Item -LiteralPath $output
}
finally { $writer.Dispose() }
