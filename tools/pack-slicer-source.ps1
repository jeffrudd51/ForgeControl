<#
.SYNOPSIS
  Makes ForgeControl-Slicer-source.zip: the complete source code of ForgeControl Slicer, for the release page
  (publish-release.ps1 posts it next to the setup). The AGPL asks for it: the setup contains the built slicer.

.DESCRIPTION
  The changed OrcaSlicer tree the slicer is built from, without what a build makes, and the scripts that make the
  changes and build it (in forgecontrol\). Stops when the source is newer than the built slicer: then the two don't match.
#>
param(
    [string]$Source,
    [string]$Out,
    [string]$Version = '2.5.4'
)
$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
if (-not $Source) { $Source = Join-Path $here "..\..\OrcaSlicer\OrcaSlicer-$Version" }
if (-not $Out) { $Out = Join-Path $here '..\build-cache\ForgeControl-Slicer-source.zip' }
$Source = (Resolve-Path $Source).Path.TrimEnd('\')
$Out = [IO.Path]::GetFullPath($Out)
New-Item -ItemType Directory -Force (Split-Path $Out) | Out-Null
$scripts = Split-Path $Source
$names = 'apply-forge-patch.ps1', 'forge-brand.ps1', 'forge-design.ps1', 'forge-fins.ps1', 'forge-look.ps1', 'forge-profiles.ps1', 'forge-spectrum.ps1', 'forge-theme.ps1', 'trim-profiles.ps1', 'run-build.ps1'

# Every file but the build's own output, editor state and the project's AI helper files.
$skip = '^(build|\.vs|\.git|\.agents|\.claude)\\|^deps\\(build|DL_CACHE)\\'
$files = @(foreach ($top in Get-ChildItem -LiteralPath $Source -Force) {
    if ("$($top.Name)\" -match $skip) { continue }
    if ($top.PSIsContainer) { Get-ChildItem -LiteralPath $top.FullName -Recurse -File -Force } else { $top }
}) | Where-Object { $_.FullName.Substring($Source.Length + 1) -notmatch $skip }

$dll = Get-Item (Join-Path $Source 'build\src\Release\OrcaSlicer.dll')
$newer = @($files | Where-Object { $_.Extension -in '.cpp', '.hpp', '.h', '.c', '.cc' -and $_.LastWriteTimeUtc -gt $dll.LastWriteTimeUtc })
if ($newer) { throw "The slicer's source is newer than its build ($($newer[0].FullName)). Build it first: OrcaSlicer\run-build.ps1 -SlicerOnly." }

$own = @($names | ForEach-Object { Get-Item (Join-Path $scripts $_) })
$plugin = Get-Item (Join-Path $scripts 'forge-fins\support_fins_orca.py')
$all = @($files) + $own + $plugin
$stamp = '{0}|{1}|{2}' -f $all.Count, ($all | Measure-Object Length -Sum).Sum, (($all | ForEach-Object { $_.LastWriteTimeUtc.Ticks }) | Measure-Object -Maximum).Maximum
$stampFile = "$Out.stamp"
if ((Test-Path $Out) -and (Test-Path $stampFile) -and (Get-Content $stampFile -Raw).Trim() -eq $stamp) { Write-Host 'Slicer source: using the cached zip'; return }

$readme = @"
ForgeControl Slicer: source code
================================

ForgeControl Slicer is a changed version of OrcaSlicer $Version (https://github.com/OrcaSlicer/OrcaSlicer), changed for
ForgeControl (https://github.com/jeffrudd51/ForgeControl) from December 2026 on. It is not made or supported by the
OrcaSlicer project. Like OrcaSlicer, it is licensed under the GNU Affero General Public License, version 3: see
LICENSE.txt. There is no warranty.

This folder is the complete source the program is built from, with the changes already made. What was changed:
- forgecontrol\apply-forge-patch.ps1: running inside ForgeControl's window, and handing prints and saved files to it
- forgecontrol\forge-brand.ps1, forge-theme.ps1, forge-look.ps1, forge-design.ps1: name, icons, colors and layout
- forgecontrol\forge-profiles.ps1: your own print profiles go before the built-in ones
- forgecontrol\forge-spectrum.ps1: mixed colors never split into slices too thin to print, blends shown as they were measured, and Match a Color
- forgecontrol\forge-fins.ps1: the Support fins switch. It runs support_fins_orca.py (https://github.com/gittrahan/support-fins,
  MIT), unchanged, with numpy 2.5.5 and mini-racer 0.14.1 from https://pypi.org. The setup has these in resources\forge_fins.
- forgecontrol\trim-profiles.ps1: printer profiles ForgeControl doesn't use are left out
Each script's comments say what every change is for. To see them all, compare this folder with OrcaSlicer $Version.

To build it on Windows (Visual Studio 2022 with C++, CMake, Git and Strawberry Perl, as for OrcaSlicer), in this folder:
  build_win.bat -d      the libraries, downloaded and built (this takes long)
  build_win.bat -s      the slicer, in build\src\Release
"@

Write-Host "Slicer source: packing $($files.Count) files..."
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
if (Test-Path $Out) { Remove-Item $Out -Force }
$zip = [IO.Compression.ZipFile]::Open($Out, 'Create')
try {
    $root = "ForgeControl-Slicer-$Version"
    $e = $zip.CreateEntry("$root/README-FORGECONTROL.txt")
    $w = New-Object IO.StreamWriter($e.Open(), (New-Object Text.UTF8Encoding $false))
    try { $w.Write($readme) } finally { $w.Dispose() }
    foreach ($f in @($own) + $plugin) { [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $f.FullName, "$root/forgecontrol/$($f.Name)", 'Optimal') }
    foreach ($f in $files) { [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $f.FullName, "$root/" + $f.FullName.Substring($Source.Length + 1).Replace('\', '/'), 'Optimal') }
} finally { $zip.Dispose() }
Set-Content $stampFile $stamp
Write-Host ("Slicer source: {0:N0} MB" -f ((Get-Item $Out).Length / 1MB))
