# Erzeugt icon.svg und app.ico aus derselben Zeichnung: ein Lautstärkeregler, der über 100 % (oben) hinausgedreht ist.
param([string]$Preview)
Add-Type -AssemblyName PresentationCore, WindowsBase
$inv = [Globalization.CultureInfo]::InvariantCulture
$tile = '#2B47E8'; $normal = '#FFFFFF'; $boost = '#FFB52E'

function Get-Shape([bool]$small) {
    # Kleine Größen bekommen dickere Striche und eine größere Lücke, sonst verschwimmen sie.
    if ($small) { $s = @{ R = 19.0; W = 9.5; Gap = 24; Tip = 6.5; Pw = 8.5; Cy = 35.0 } }
    else { $s = @{ R = 20.0; W = 7.0; Gap = 15; Tip = 11.0; Pw = 7.0; Cy = 35.5 } }
    $pt = { param($deg, $r) $a = $deg * [Math]::PI / 180
        [string]::Format($inv, '{0:0.##},{1:0.##}', 32 + $r * [Math]::Sin($a), $s.Cy - $r * [Math]::Cos($a)) }
    $rs = $s.R.ToString($inv)
    @(
        @{ D = "M$(& $pt (-135) $s.R) A$rs,$rs 0 0 1 $(& $pt (-$s.Gap) $s.R)"; C = $normal; W = $s.W },
        @{ D = "M$(& $pt $s.Gap $s.R) A$rs,$rs 0 0 1 $(& $pt 135 $s.R)"; C = $boost; W = $s.W },
        @{ D = "M$(& $pt 0 0) L$(& $pt 50 $s.Tip)"; C = $normal; W = $s.Pw }
    )
}

$svg = "<svg xmlns=`"http://www.w3.org/2000/svg`" viewBox=`"0 0 64 64`">`n  <rect width=`"64`" height=`"64`" rx=`"15`" fill=`"$tile`"/>`n"
foreach ($p in Get-Shape $false) {
    $svg += "  <path d=`"$($p.D)`" fill=`"none`" stroke=`"$($p.C)`" stroke-width=`"$($p.W.ToString($inv))`" stroke-linecap=`"round`"/>`n"
}
[IO.File]::WriteAllText("$PSScriptRoot\icon.svg", $svg + "</svg>`n")

function Get-Brush($c) { New-Object Windows.Media.SolidColorBrush ([Windows.Media.ColorConverter]::ConvertFromString($c)) }
function Get-Png([int]$size) {
    $v = New-Object Windows.Media.DrawingVisual
    $dc = $v.RenderOpen()
    $dc.PushTransform((New-Object Windows.Media.ScaleTransform ($size / 64), ($size / 64)))
    $dc.DrawRoundedRectangle((Get-Brush $tile), $null, (New-Object Windows.Rect 0, 0, 64, 64), 15, 15)
    foreach ($p in Get-Shape ($size -le 24)) {
        $pen = New-Object Windows.Media.Pen (Get-Brush $p.C), $p.W
        $pen.StartLineCap = $pen.EndLineCap = 'Round'
        $dc.DrawGeometry($null, $pen, [Windows.Media.Geometry]::Parse($p.D))
    }
    $dc.Close()
    $bmp = New-Object Windows.Media.Imaging.RenderTargetBitmap $size, $size, 96, 96, ([Windows.Media.PixelFormats]::Pbgra32)
    $bmp.Render($v)
    $enc = New-Object Windows.Media.Imaging.PngBitmapEncoder
    $enc.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bmp))
    $m = New-Object IO.MemoryStream
    $enc.Save($m)
    , $m.ToArray()
}

$sizes = 16, 20, 24, 32, 40, 48, 64, 256
$images = foreach ($s in $sizes) { , (Get-Png $s) }
$w = New-Object IO.BinaryWriter ([IO.File]::Create("$PSScriptRoot\app.ico"))
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $w.Write([byte]($sizes[$i] % 256)); $w.Write([byte]($sizes[$i] % 256)); $w.Write([uint16]0)
    $w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]$images[$i].Length); $w.Write([uint32]$offset)
    $offset += $images[$i].Length
}
foreach ($img in $images) { $w.Write([byte[]]$img) }
$w.Close()

if ($Preview) {
    # Übersicht aller Größen auf hellem und dunklem Grund
    $v = New-Object Windows.Media.DrawingVisual
    $dc = $v.RenderOpen()
    $dc.DrawRectangle((Get-Brush '#F3F3F3'), $null, (New-Object Windows.Rect 0, 0, 620, 280))
    $dc.DrawRectangle((Get-Brush '#1C1C1E'), $null, (New-Object Windows.Rect 0, 280, 620, 100))
    foreach ($y in 0, 280) {
        $x = 12
        foreach ($s in $(if ($y) { 64, 48, 40, 32, 24, 20, 16 } else { 256, 64, 48, 32, 24, 20, 16 })) {
            $ms = New-Object IO.MemoryStream (, [byte[]](Get-Png $s))
            $dc.DrawImage([Windows.Media.Imaging.BitmapFrame]::Create($ms), (New-Object Windows.Rect $x, ($y + 12), $s, $s))
            $x += $s + 14
        }
    }
    $dc.Close()
    $bmp = New-Object Windows.Media.Imaging.RenderTargetBitmap 620, 380, 96, 96, ([Windows.Media.PixelFormats]::Pbgra32)
    $bmp.Render($v)
    $enc = New-Object Windows.Media.Imaging.PngBitmapEncoder
    $enc.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bmp))
    $f = [IO.File]::Create($Preview); $enc.Save($f); $f.Close()
}
