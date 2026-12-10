<#
.SYNOPSIS
  Takes a picture of the running ForgeControl window and covers every IP address in it.

.DESCRIPTION
  For pictures in the README or a release note: the printers, the names and the plates stay as they are; each address
  becomes a dark bar, the same colour as the window behind it. It finds the addresses in the window's own text, so it
  covers exactly those and nothing else.

  Run it while ForgeControl is open on the tab you want (Printers, Library, and so on). The app is brought to the front
  for the picture, then left as it was.

.PARAMETER Out
  Where the picture goes. Default: %TEMP%\forgecontrol-shot\main-window.png

.PARAMETER Width
  Width of the saved picture. Default 1600.

.EXAMPLE
  powershell -NoProfile -ExecutionPolicy Bypass -File tools\mask-screenshot.ps1 -Out docs\main-window.png

.NOTES
  Look at the picture before you publish it. It cannot know about a name or a file path you'd rather not show.
#>
param(
    [string]$Out = (Join-Path $env:TEMP "forgecontrol-shot\main-window.png"),
    [int]$Width = 1600
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing, System.Windows.Forms

Add-Type @"
using System;
using System.Runtime.InteropServices;
public class Shot {
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
}
"@

$app = Get-Process ForgeControl -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $app -or $app.MainWindowHandle -eq 0) { throw "ForgeControl isn't open. Start it on the tab you want, then run this again." }

[void][Shot]::SetForegroundWindow($app.MainWindowHandle)
Start-Sleep -Seconds 2
$window = [System.Windows.Automation.AutomationElement]::FromHandle($app.MainWindowHandle)

$rect = New-Object Shot+RECT
[void][Shot]::GetWindowRect($app.MainWindowHandle, [ref]$rect)
$w = $rect.Right - $rect.Left
$h = $rect.Bottom - $rect.Top
if ($w -lt 200 -or $h -lt 200) { throw "The ForgeControl window is too small to photograph." }

$shot = New-Object System.Drawing.Bitmap($w, $h)
$g = [System.Drawing.Graphics]::FromImage($shot)
try { $g.CopyFromScreen($rect.Left, $rect.Top, 0, 0, (New-Object System.Drawing.Size($w, $h))) } catch { }
$g.Dispose()

# Every text in the window that is an IP address (four numbers 0-255, dots between).
$masked = 0
$texts = $window.FindAll('Descendants', (New-Object System.Windows.Automation.PropertyCondition(
    [System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text)))
foreach ($t in $texts) {
    if ($t.Current.Name -notmatch '\b\d{1,3}(\.\d{1,3}){3}\b') { continue }
    $b = $t.Current.BoundingRectangle
    if ($b.IsEmpty -or $b.Width -lt 1) { continue }
    $x = [int]($b.X - $rect.Left) - 6
    $y = [int]($b.Y - $rect.Top) - 4
    $bw = [int]$b.Width + 16
    $bh = [int]$b.Height + 8
    if ($x -lt 0 -or $y -lt 0 -or ($x + $bw) -gt $w -or ($y + $bh) -gt $h) { continue }
    $paint = [System.Drawing.Graphics]::FromImage($shot)
    $brush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 26, 26, 26))
    $paint.FillRectangle($brush, $x, $y, $bw, $bh)
    $paint.Dispose()
    $brush.Dispose()
    $masked++
}

# The title bar has no use in a README picture.
$crop = [System.Drawing.Rectangle]::new(0, 40, $w, ($h - 40))
$body = $shot.Clone($crop, $shot.PixelFormat)
$tall = [int][Math]::Round($body.Height * ($Width / $body.Width))
$small = New-Object System.Drawing.Bitmap($Width, $tall)
$resize = [System.Drawing.Graphics]::FromImage($small)
$resize.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
$resize.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
$resize.DrawImage($body, 0, 0, $Width, $tall)
$resize.Dispose()

New-Item -ItemType Directory -Force (Split-Path -Parent $Out) | Out-Null
$stream = New-Object System.IO.MemoryStream
$small.Save($stream, [System.Drawing.Imaging.ImageFormat]::Png)
[System.IO.File]::WriteAllBytes($Out, $stream.ToArray())
$stream.Dispose()
$shot.Dispose(); $body.Dispose(); $small.Dispose()

"Screenshot: $Out ($Width x $tall), $masked address(es) covered."
"Look at it before you publish it."
