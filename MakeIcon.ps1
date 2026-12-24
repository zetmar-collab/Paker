Add-Type -AssemblyName PresentationCore,WindowsBase
$visual=[Windows.Media.DrawingVisual]::new()
$ctx=$visual.RenderOpen()
function Add-PakerShape([string]$color,[string]$shape){
    $brush=[Windows.Media.SolidColorBrush]::new([Windows.Media.ColorConverter]::ConvertFromString($color))
    $ctx.DrawGeometry($brush,$null,[Windows.Media.Geometry]::Parse($shape))
}
$ctx.DrawRoundedRectangle([Windows.Media.SolidColorBrush]::new([Windows.Media.ColorConverter]::ConvertFromString('#112B45')),$null,[Windows.Rect]::new(4,4,248,248),56,56)
Add-PakerShape '#89FFE2' 'M 128,29 L 222,74 128,121 34,74 Z'
Add-PakerShape '#38D5BB' 'M 34,86 L 122,130 122,229 34,181 Z'
Add-PakerShape '#00978C' 'M 134,130 L 222,86 222,181 134,229 Z'
Add-PakerShape '#10435B' 'M 73,56 L 90,47 184,93 167,102 Z'
Add-PakerShape '#FFCA63' 'M 167,114 L 185,105 185,148 176,146 167,157 Z'
$ctx.Close()
$sizes=16,20,24,32,40,48,64,96,128,256
$writer=[IO.BinaryWriter]::new([IO.File]::Create((Join-Path $PSScriptRoot 'PakerApp\Paker.ico')))
$writer.Write([int16]0);$writer.Write([int16]1);$writer.Write([int16]$sizes.Count)
$frames=[IO.MemoryStream]::new()
foreach($s in $sizes){
    $b=[Windows.Media.Imaging.RenderTargetBitmap]::new($s,$s,96*$s/256,96*$s/256,[Windows.Media.PixelFormats]::Pbgra32)
    $b.Render($visual)
    $png=[Windows.Media.Imaging.PngBitmapEncoder]::new()
    $png.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($b))
    $stream=[IO.MemoryStream]::new()
    $png.Save($stream)
    $writer.Write([byte]($s%256));$writer.Write([byte]($s%256));$writer.Write([int16]0)
    $writer.Write([int16]1);$writer.Write([int16]32)
    $writer.Write([int]$stream.Length);$writer.Write([int](6+16*$sizes.Count+$frames.Length))
    $stream.WriteTo($frames)
    $stream.Dispose()
}
$writer.Write($frames.ToArray())
$writer.Dispose()
$frames.Dispose()
