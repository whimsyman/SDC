$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Drawing
function New-DeckIcon([string]$Path, [string]$Color, [string]$Light, [switch]$Manager) {
    $folder = Split-Path -Parent $Path
    New-Item -ItemType Directory -Path $folder -Force | Out-Null
    $sizes = @(16, 20, 24, 32, 40, 48, 64, 128, 256)
    $pieces = [Collections.Generic.List[byte[]]]::new()
    foreach ($s in $sizes) {
        $bmp = [Drawing.Bitmap]::new($s, $s)
        $g = [Drawing.Graphics]::FromImage($bmp)
        $g.SmoothingMode = [Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $g.ScaleTransform(($s / 100.0), ($s / 100.0))
        $back = [Drawing.SolidBrush]::new([Drawing.ColorTranslator]::FromHtml("#101922"))
        $fill = [Drawing.Drawing2D.LinearGradientBrush]::new([Drawing.Rectangle]::new(0,0,100,100),
            [Drawing.ColorTranslator]::FromHtml($Light),[Drawing.ColorTranslator]::FromHtml($Color),65.0)
        $shape = [Drawing.Drawing2D.GraphicsPath]::new()
        $shape.AddArc(1,1,42,42,180,90)
        $shape.AddArc(57,1,42,42,270,90)
        $shape.AddArc(57,57,42,42,0,90)
        $shape.AddArc(1,57,42,42,90,90)
        $shape.CloseFigure()
        $g.FillPath($back,$shape)
        $shape.Reset()
        if ($Manager) {
            for ($i=0; $i -lt 3; $i++) {
                $x = 22 + $i * 23
                $y = @(36,61,44)[$i]
                $g.FillRectangle($fill,$x+5,20,6,60)
                $g.FillEllipse($fill,$x-4,$y-12,24,24)
                $g.FillEllipse($back,$x+3,$y-5,10,10)
            }
        } else {
            $shape.AddLine(26,21,57,21)
            $shape.AddBezier(57,21,99,21,91,79,50,79)
            $shape.AddLine(50,79,14,79)
            $shape.AddLine(14,79,21,65)
            $shape.AddLine(21,65,50,65)
            $shape.AddBezier(50,65,71,65,78,35,55,35)
            $shape.AddLine(55,35,19,35)
            $shape.CloseFigure()
            $g.FillPath($fill,$shape)
            $shape.Reset()
            $shape.AddLine(19,43,53,43)
            $shape.AddLine(53,43,46,57)
            $shape.AddLine(46,57,12,57)
            $shape.CloseFigure()
            $g.FillPath($fill,$shape)
        }
        $g.Dispose(); $fill.Dispose(); $shape.Dispose(); $back.Dispose()
        $data = [IO.MemoryStream]::new()
        $bmp.Save($data, [Drawing.Imaging.ImageFormat]::Png)
        $pieces.Add($data.ToArray())
        $bmp.Dispose(); $data.Dispose()
    }
    $file = [IO.BinaryWriter]::new([IO.File]::Create($Path))
    try {
        $file.Write([uint16]0); $file.Write([uint16]1); $file.Write([uint16]$pieces.Count)
        [int]$pos = 6 + 16*$pieces.Count
        for ($i = 0; $i -lt $pieces.Count; $i++) {
            $edge = [byte]($sizes[$i] % 256)
            $file.Write($edge); $file.Write($edge); $file.Write([uint16]0)
            $file.Write([uint16]1); $file.Write([uint16]32)
            $file.Write([int]$pieces[$i].Length); $file.Write($pos)
            $pos += $pieces[$i].Length
        }
        foreach ($part in $pieces) { $file.Write([byte[]]$part) }
    } finally { $file.Dispose() }
}
New-DeckIcon (Join-Path $PSScriptRoot '..\src\Deckshift\Assets\Deckshift.ico') '#10BFCA' '#84FFDC'
New-DeckIcon (Join-Path $PSScriptRoot '..\src\DeckManager\Assets\DeckManager.ico') '#8174FF' '#CED7FF' -Manager
