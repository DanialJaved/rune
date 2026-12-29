# Regenerate Rune's two native cursors on Windows. The 32-unit design leaves
# transparent space around a roughly 19 DIP hand. Hotspot is the palm centre.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$sizes = 32,40,48,56,64,80,96,128
foreach ($name in 'OpenHand','ClosedHand') {
    $stream = [IO.MemoryStream]::new()
    $writer = [IO.BinaryWriter]::new($stream)
    $writer.Write([uint16]0)
    $writer.Write([uint16]2)
    $writer.Write([uint16]$sizes.Count)
    $offset = 6 + 16 * $sizes.Count
    foreach ($size in $sizes) {
        $bitmap = [Drawing.Bitmap]::new($size, $size)
        $g = [Drawing.Graphics]::FromImage($bitmap)
        $g.SmoothingMode = 'AntiAlias'
        $g.ScaleTransform($size / 32, $size / 32)
        $path = [Drawing.Drawing2D.GraphicsPath]::new()
        if ($name -eq 'OpenHand') {
            $path.AddBezier(9,20, 4,14, 7,13, 11,17)
            $path.AddLine(11,17, 9,10)
            $path.AddBezier(9,10, 8,7, 11,6, 12,9)
            $path.AddLine(12,9, 14,14)
            $path.AddLine(14,14, 13,7)
            $path.AddBezier(13,7, 13,4, 16,4, 16,7)
            $path.AddLine(16,7, 17,14)
            $path.AddLine(17,14, 18,8)
            $path.AddBezier(18,8, 18,5, 22,6, 21,9)
            $path.AddLine(21,9, 20,15)
            $path.AddLine(20,15, 22,11)
            $path.AddBezier(22,11, 23,8, 26,10, 25,12)
            $path.AddBezier(25,12, 23,18, 24,20, 21,24)
        } else {
            $path.AddBezier(9,20, 6,16, 7,13, 10,14)
            $path.AddBezier(10,14, 9,10, 11,9, 13,11)
            $path.AddBezier(13,11, 13,8, 16,8, 17,10)
            $path.AddBezier(17,10, 18,8, 21,9, 21,11)
            $path.AddBezier(21,11, 25,10, 25,16, 24,18)
            $path.AddLine(24,18, 21,24)
        }
        $path.AddLines([Drawing.Point[]]@([Drawing.Point]::new(21,26),
            [Drawing.Point]::new(13,26), [Drawing.Point]::new(13,24)))
        $path.CloseFigure()
        $pen = [Drawing.Pen]::new([Drawing.Color]::Black, 1.2)
        $pen.LineJoin = 'Round'
        $g.FillPath([Drawing.Brushes]::White, $path)
        $g.DrawPath($pen, $path)
        if ($name -eq 'ClosedHand') {
            $g.DrawLine($pen, 10,14, 14,17)
            $g.DrawLine($pen, 13,11, 13,14)
            $g.DrawLine($pen, 17,10, 17,14)
            $g.DrawLine($pen, 21,11, 21,14)
        }
        $png = [IO.MemoryStream]::new()
        $bitmap.Save($png, [Drawing.Imaging.ImageFormat]::Png)
        $writer.Write([byte]$size)
        $writer.Write([byte]$size)
        $writer.Write([uint16]0)
        $writer.Write([uint16]($size / 2))
        $writer.Write([uint16]($size / 2))
        $writer.Write([uint32]$png.Length)
        $writer.Write([uint32]$offset)
        $next = $stream.Position
        $stream.Position = $offset
        $writer.Write($png.ToArray())
        $offset = $stream.Position
        $stream.Position = $next
        $png.Dispose()
        $pen.Dispose()
        $path.Dispose()
        $g.Dispose()
        $bitmap.Dispose()
    }
    [IO.File]::WriteAllBytes("$PSScriptRoot/../src/Rune.App/Assets/$name.cur", $stream.ToArray())
    $writer.Dispose()
}
