param([string]$OutDir)
# Draws ForgeControl's icon (the logo mark from src\ForgeControl\Assets\Brand.xaml) at every size Windows uses,
# then writes app.png (512) and a multi-size app.ico. Change the logo in Brand.xaml, then run this again.
Add-Type -AssemblyName PresentationCore, PresentationFramework, WindowsBase
$ErrorActionPreference = 'Stop'
New-Item -ItemType Directory -Force $OutDir | Out-Null

function Brush([string]$hex) { $b = New-Object System.Windows.Media.SolidColorBrush ([System.Windows.Media.ColorConverter]::ConvertFromString($hex)); $b.Freeze(); $b }
function Rect([double]$x1, [double]$y1, [double]$x2, [double]$y2) { New-Object System.Windows.Rect ($x1, $y1, ($x2 - $x1), ($y2 - $y1)) }
function LinGrad([string]$a, [string]$b) {
  $g = New-Object System.Windows.Media.LinearGradientBrush ([System.Windows.Media.ColorConverter]::ConvertFromString($a)), ([System.Windows.Media.ColorConverter]::ConvertFromString($b)), 90
  $g.Freeze(); $g
}

# A classic icon image (32-bit BGRA bitmap + empty AND mask), for the small sizes the tray and older Windows parts use.
function ToDib($bmp, [int]$size) {
  $stride = $size * 4
  $px = New-Object byte[] ($stride * $size)
  $bmp.CopyPixels($px, $stride, 0)
  for ($i = 0; $i -lt $px.Length; $i += 4) {   # premultiplied → straight alpha
    $a = $px[$i + 3]
    if ($a -gt 0 -and $a -lt 255) { for ($c = 0; $c -lt 3; $c++) { $px[$i + $c] = [byte][Math]::Min(255, [Math]::Round($px[$i + $c] * 255.0 / $a)) } }
  }
  $ms = New-Object System.IO.MemoryStream
  $w = New-Object System.IO.BinaryWriter $ms
  $w.Write([uint32]40); $w.Write([int32]$size); $w.Write([int32]($size * 2)); $w.Write([uint16]1); $w.Write([uint16]32)
  $w.Write([uint32]0); $w.Write([uint32]0); $w.Write([int32]0); $w.Write([int32]0); $w.Write([uint32]0); $w.Write([uint32]0)
  for ($row = $size - 1; $row -ge 0; $row--) { $w.Write($px, $row * $stride, $stride) }   # bottom-up
  $maskStride = [int]([Math]::Ceiling($size / 32.0) * 4)
  $w.Write((New-Object byte[] ($maskStride * $size)))
  $w.Flush()
  , $ms.ToArray()
}

$script:AsDib = $false

$brand = [Windows.Markup.XamlReader]::Parse([IO.File]::ReadAllText((Join-Path $PSScriptRoot '..\src\ForgeControl\Assets\Brand.xaml')))

function Render([int]$size) {
  # 32 px and smaller: the simplified mark, so it still reads in the tray and title bars
  $img = if ($size -le 32) { $brand['ForgeLogoMarkSmall'] } else { $brand['ForgeLogoMark'] }
  $dv = New-Object System.Windows.Media.DrawingVisual
  [System.Windows.Media.RenderOptions]::SetEdgeMode($dv, [System.Windows.Media.EdgeMode]::Unspecified)
  $dc = $dv.RenderOpen()
  $dc.DrawImage($img, (New-Object System.Windows.Rect 0, 0, $size, $size))
  $dc.Close()
  $bmp = New-Object System.Windows.Media.Imaging.RenderTargetBitmap $size, $size, 96, 96, ([System.Windows.Media.PixelFormats]::Pbgra32)
  $bmp.Render($dv)
  if ($script:AsDib) { return , (ToDib $bmp $size) }
  $enc = New-Object System.Windows.Media.Imaging.PngBitmapEncoder
  $enc.Frames.Add([System.Windows.Media.Imaging.BitmapFrame]::Create($bmp))
  $ms = New-Object System.IO.MemoryStream
  $enc.Save($ms)
  , $ms.ToArray()
}

[IO.File]::WriteAllBytes((Join-Path $OutDir 'app.png'), (Render 512))

# app.ico: one PNG entry per size
$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$images = $sizes | ForEach-Object { $script:AsDib = $_ -le 48; , (Render $_) }
$script:AsDib = $false
$ms = New-Object System.IO.MemoryStream
$w = New-Object System.IO.BinaryWriter $ms
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
  $s = $sizes[$i]; $len = $images[$i].Length
  $w.Write([byte]($(if ($s -ge 256) { 0 } else { $s }))); $w.Write([byte]($(if ($s -ge 256) { 0 } else { $s })))
  $w.Write([byte]0); $w.Write([byte]0); $w.Write([uint16]1); $w.Write([uint16]32)
  $w.Write([uint32]$len); $w.Write([uint32]$offset); $offset += $len
}
foreach ($img in $images) { $w.Write($img) }
$w.Flush()
[IO.File]::WriteAllBytes((Join-Path $OutDir 'app.ico'), $ms.ToArray())

# A preview sheet: the icon at 256, 64, 48, 32, 24 and 16 on dark and light backgrounds
foreach ($s in 256, 64, 32, 16) { [IO.File]::WriteAllBytes((Join-Path $OutDir "preview-$s.png"), (Render $s)) }
"done: $OutDir"
