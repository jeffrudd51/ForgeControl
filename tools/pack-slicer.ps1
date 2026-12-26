<#
.SYNOPSIS
  Puts ForgeControl Slicer inside ForgeControl-Setup.exe (run by the Release publish, after NameSetup).

.DESCRIPTION
  Gathers our OrcaSlicer build (program, python, resources with the junction resolved, the Visual C++ runtime),
  zips it (cached in build-cache\ until the build changes) and appends it to the setup file with a trailer that
  Services\SlicerPayload.cs reads:  [zip][SHA-256 hex, 64 chars][zip length, 8 bytes LE]["FGSLICER"].
#>
param(
    [Parameter(Mandatory)][string]$Exe,
    [string]$Build,
    [string]$Cache
)
$ErrorActionPreference = 'Stop'
# (Windows PowerShell has no $PSScriptRoot in param defaults)
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
if (-not $Build) { $Build = Join-Path $here '..\..\OrcaSlicer\OrcaSlicer-2.5.4\build\src\Release' }
if (-not $Cache) { $Cache = Join-Path $here '..\build-cache' }
$Build = (Resolve-Path $Build).Path
if (-not (Test-Path (Join-Path $Build 'orca-slicer.exe'))) { throw "No slicer build at $Build (run OrcaSlicer\run-build.ps1 -SlicerOnly)." }
New-Item -ItemType Directory -Force $Cache | Out-Null
$zip = Join-Path $Cache 'forge-slicer.zip'
$stampFile = "$zip.stamp"

# What goes in: everything the slicer runs with, nothing that's only for building or debugging.
$skip = '\.(pdb|lib|exp|ilk)$|^OrcaSlicer_profile_validator\.'
$vs = & "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe" -latest -products * -property installationPath
$crt = Get-ChildItem "$vs\VC\Redist\MSVC\*\x64\Microsoft.VC*.CRT" -Directory | Sort-Object FullName | Select-Object -Last 1
if (-not $crt) { throw "Can't find the Visual C++ runtime in $vs\VC\Redist." }
# Support fins: the plugin, its Python packages and their licenses (OrcaSlicer\forge-fins.ps1 says how they are used).
$fins = Join-Path $Build '..\..\..\..\forge-fins'
foreach ($need in 'support_fins_orca.py', 'packages\numpy', 'packages\py_mini_racer') { if (-not (Test-Path (Join-Path $fins $need))) { throw "Support fins: $need is missing in $fins." } }
$sources = @(Get-ChildItem $Build -File | Where-Object { $_.Name -notmatch $skip }) +
           @(Get-ChildItem (Join-Path $Build 'python') -Recurse -File) +
           @(Get-ChildItem ((Get-Item (Join-Path $Build 'resources')).Target | Select-Object -First 1) -Recurse -File) +
           @(Get-ChildItem $crt.FullName -File) +
           @(Get-Item (Join-Path $Build '..\..\..\LICENSE.txt')) +
           @(Get-ChildItem $fins -Recurse -File)
$stamp = '{0}|{1}|{2}' -f $sources.Count, ($sources | Measure-Object Length -Sum).Sum, (($sources | ForEach-Object { $_.LastWriteTimeUtc.Ticks }) | Measure-Object -Maximum).Maximum

if ((Test-Path $zip) -and (Test-Path $stampFile) -and (Get-Content $stampFile -Raw).Trim() -eq $stamp) {
    Write-Host "ForgeControl Slicer: using the cached zip"
} else {
    Write-Host "ForgeControl Slicer: packing $($sources.Count) files..."
    $stage = Join-Path $Cache 'stage'
    if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
    New-Item -ItemType Directory $stage | Out-Null
    Get-ChildItem $Build -File | Where-Object { $_.Name -notmatch $skip } | Copy-Item -Destination $stage
    Get-ChildItem $crt.FullName -File | Copy-Item -Destination $stage
    Copy-Item (Join-Path $Build '..\..\..\LICENSE.txt') $stage   # the slicer's license (AGPL-3.0)
    robocopy (Join-Path $Build 'python') (Join-Path $stage 'python') /E /NFL /NDL /NJH /NJS /NP | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "Copying python failed ($LASTEXITCODE)." }
    robocopy (Join-Path $Build 'resources') (Join-Path $stage 'resources') /E /NFL /NDL /NJH /NJS /NP | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "Copying resources failed ($LASTEXITCODE)." }
    robocopy $fins (Join-Path $stage 'resources\forge_fins') /E /XD __pycache__ /NFL /NDL /NJH /NJS /NP | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "Copying the support fins failed ($LASTEXITCODE)." }
    # Not needed by ForgeControl Slicer: Bambu printers' error-code texts (106 MB, only read for Bambu devices; the slicer
    # copes without them) and every translation but English (ForgeControl is in English).
    Remove-Item (Join-Path $stage 'resources\hms') -Recurse -Force -ErrorAction SilentlyContinue
    Get-ChildItem (Join-Path $stage 'resources\i18n') -Directory | Where-Object Name -ne 'en' | Remove-Item -Recurse -Force
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    if (Test-Path $zip) { Remove-Item $zip -Force }
    [IO.Compression.ZipFile]::CreateFromDirectory($stage, $zip, [IO.Compression.CompressionLevel]::Optimal, $false)
    Remove-Item $stage -Recurse -Force
    Set-Content $stampFile $stamp
}

$hash = (Get-FileHash $zip -Algorithm SHA256).Hash
$length = (Get-Item $zip).Length
$out = [IO.File]::Open((Resolve-Path $Exe).Path, 'Append', 'Write')
try {
    $in = [IO.File]::OpenRead($zip)
    try { $in.CopyTo($out) } finally { $in.Dispose() }
    [byte[]]$trailer = [Text.Encoding]::ASCII.GetBytes($hash) + [BitConverter]::GetBytes([long]$length) + [Text.Encoding]::ASCII.GetBytes('FGSLICER')
    $out.Write($trailer, 0, $trailer.Length)
} finally { $out.Dispose() }
Write-Host ("ForgeControl Slicer: added {0:N0} MB to {1}" -f ($length / 1MB), (Split-Path $Exe -Leaf))
