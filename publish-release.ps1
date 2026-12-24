<#
.SYNOPSIS
  Builds ForgeControl and publishes it as a GitHub release, so every ForgeControl and ForgeControl Server offers it
  (and their clients follow).

.DESCRIPTION
  1. dotnet publish -> dist\ForgeControl-Setup.exe, then a start check (--selfcheck, in a throwaway profile)
  2. latest.json (version, file, SHA-256, size, notes), signed with the release key -> latest.json.sig
  3. gh release create v<version> on github.com/jeffrudd51/ForgeControl, with four files:
       ForgeControl-Setup.exe   the installer (the download link's file)
       latest.json              what the app reads to find the newest version
       latest.json.sig          its signature (the app installs nothing that doesn't match it)
     An alpha, beta or rc version is marked as a prerelease. An existing release gets its files replaced.
       ForgeControl-Slicer-source.zip   the slicer's source code (the AGPL asks for it; tools\pack-slicer-source.ps1)
  4. Reads the release back from GitHub's API and checks the signature, the version and the size.

  The release key is %APPDATA%\ForgeControl-release\update-signing-key.pem. Keep a backup of it: without it, no
  installed copy will accept a new update (they'd need a manual reinstall with a new key built in).

.EXAMPLE
  .\publish-release.ps1 -Notes "Updates come from GitHub; the wizard is a pane"
#>
param(
    [string]$Notes = "",
    [string]$Repo = "jeffrudd51/ForgeControl",
    [string]$Gh = "C:\Program Files\GitHub CLI\gh.exe",
    [string]$Git = "C:\Program Files\Git\cmd\git.exe",
    [string]$Key = "$env:APPDATA\ForgeControl-release\update-signing-key.pem",
    # Install the new build on this PC too (the server), by a one-shot scheduled task, then check its version.
    [switch]$UpdateServer
)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$signer = Join-Path $root 'tools\ReleaseSigner'

if (-not (Test-Path $Key)) { throw "No release key at $Key (restore your backup, or run: dotnet run --project `"$signer`" -- keygen `"$Key`")." }
if (-not (Test-Path $Gh)) { throw "No GitHub CLI at $Gh. Install it, or pass -Gh with the path to gh.exe." }
# git by its full path too: a shell without it on PATH would otherwise fail with "git is not recognized".
if (-not (Test-Path $Git)) {
    $onPath = Get-Command git -ErrorAction SilentlyContinue
    if (-not $onPath) { throw "No git at $Git. Install Git, or pass -Git with the path to git.exe." }
    $Git = $onPath.Source
}

$proj = Join-Path $root 'src\ForgeControl'
$want = ([xml](Get-Content (Join-Path $proj 'ForgeControl.csproj') -Raw)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1

# Before the build: the release's tag must point at the code that was built, and a dirty tree can't be tagged. This
# also saves a wasted build, and the build is then of exactly the commit that gets tagged.
$dirty = (& $Git -C $root status --porcelain)
# A native command that fails doesn't stop PowerShell by itself: check it, so a folder that isn't a git tree says so.
if ($LASTEXITCODE) { throw "git status failed in $root. Is it a git folder?" }
if ($dirty) { throw "There are uncommitted changes. Commit them first: the release's tag has to point at the code that was built.`n$dirty" }
$commit = (& $Git -C $root rev-parse HEAD).Trim()
$branch = (& $Git -C $root rev-parse --abbrev-ref HEAD).Trim()
$ahead = [int](& $Git -C $root rev-list --count "origin/$branch..$branch")
if ($ahead -gt 0) {
    Write-Host "Pushing $branch to GitHub ($ahead commit(s))..."
    # git writes "To https://..." to stderr, which PowerShell 5.1 turns into an error while ErrorActionPreference is
    # Stop (and the run stops before anything is built), so its output is caught and shown instead, as for the tag push.
    $branchPush = $null
    $pushOld = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try { $branchPush = & $Git -C $root push origin $branch 2>&1 | ForEach-Object { "$_" }; $branchCode = $LASTEXITCODE }
    finally { $ErrorActionPreference = $pushOld }
    if ($branchCode) { throw "Couldn't push ${branch}:`n$($branchPush -join "`n")`nThe release's source code would be out of date." }
}

# The slicer's source goes out with every setup that contains the slicer. First: it stops when the two don't match.
& (Join-Path $root 'tools\pack-slicer-source.ps1')
$slicerSource = Join-Path $root 'build-cache\ForgeControl-Slicer-source.zip'
if (-not (Test-Path $slicerSource)) { throw "No slicer source at $slicerSource." }

# Always a clean Release build: a stale incremental build once produced the previous version.
Write-Host "Building ForgeControl $want (clean)..."
foreach ($d in 'obj\Release', 'bin\Release') { $p = Join-Path $proj $d; if (Test-Path $p) { Remove-Item $p -Recurse -Force } }
$exe = Join-Path $root 'dist\ForgeControl-Setup.exe'
if (Test-Path $exe) { Remove-Item $exe -Force }
Push-Location $proj
try { dotnet publish -c Release -o ..\..\dist -v q -clp:NoSummary; if ($LASTEXITCODE) { throw "Build failed." } }
finally { Pop-Location }

if (-not (Test-Path $exe)) { throw "The build didn't produce $exe." }
$version = (Get-Item $exe).VersionInfo.ProductVersion
if ($version -ne $want) { throw "Built version $version doesn't match the project's $want; nothing was posted." }

# The app must open: a broken binding, XAML resource or tab view fails here instead of on every PC after the update.
# Its own throwaway profile: the check never reads or writes the real settings.json, its plate runs or its log, and it
# has no saved window placement. Both of its folders are removed afterwards, unless the check failed (then the log
# named in the error must still be there to read).
$checkName = "selfcheck-$([Guid]::NewGuid().ToString('N').Substring(0, 8))"
$checkRoaming = Join-Path $env:APPDATA "ForgeControl-$checkName"
$checkLocal = Join-Path $env:LOCALAPPDATA "ForgeControl-$checkName"
$checkLog = Join-Path $checkRoaming 'forgecontrol.log'
$hadProfile = Test-Path Env:FORGECONTROL_PROFILE
$oldProfile = $env:FORGECONTROL_PROFILE
$env:FORGECONTROL_PROFILE = $checkName
Write-Host "Checking that the new build opens (--selfcheck, profile $checkName)..."
$checkOk = $false
try {
    $started = Start-Process -FilePath $exe -ArgumentList '--selfcheck' -PassThru -WindowStyle Hidden
    if (-not $started.WaitForExit(180000)) {
        try { Stop-Process -Id $started.Id -Force } catch { }
        try { Get-Content $checkLog -Tail 40 | ForEach-Object { Write-Host "  $_" } } catch { }
        throw "The new build didn't finish its start check in three minutes; nothing was posted. Its log: $checkLog"
    }
    if ($started.ExitCode -ne 0) {
        try { Get-Content $checkLog -Tail 40 | ForEach-Object { Write-Host "  $_" } } catch { }
        throw "The new build failed its start check (--selfcheck); nothing was posted. Its log: $checkLog"
    }
    $checkOk = $true
}
finally {
    if ($hadProfile) { $env:FORGECONTROL_PROFILE = $oldProfile } else { Remove-Item Env:FORGECONTROL_PROFILE -ErrorAction SilentlyContinue }
    # A failed check keeps its profile: the log named in the error is the one thing that says why.
    if ($checkOk) {
        Remove-Item $checkRoaming -Recurse -Force -ErrorAction SilentlyContinue
        Remove-Item $checkLocal -Recurse -Force -ErrorAction SilentlyContinue
    } else {
        Write-Host "The start check's profile is kept, with its log: $checkLog"
    }
}
Write-Host "It opens: the main window and every tab were built."

$hash = (Get-FileHash $exe -Algorithm SHA256).Hash
$size = (Get-Item $exe).Length
Write-Host "ForgeControl $version  ($([math]::Round($size / 1MB, 1)) MB, SHA-256 $hash)"

# The three files the app reads. latest.json names the setup by the name it has on the release.
$stage = Join-Path ([IO.Path]::GetTempPath()) "ForgeControl-release-$version"
Remove-Item $stage -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force $stage | Out-Null
$manifest = [ordered]@{ version = $version; file = 'ForgeControl-Setup.exe'; sha256 = $hash; size = $size; published = (Get-Date).ToUniversalTime().ToString('o'); notes = $Notes }
[IO.File]::WriteAllText((Join-Path $stage 'latest.json'), ($manifest | ConvertTo-Json), (New-Object Text.UTF8Encoding($false)))
$public = dotnet run --project $signer -v q -- sign $Key (Join-Path $stage 'latest.json')
if ($LASTEXITCODE) { throw "Signing failed." }

$tag = "v$version"
# A tag left on an older commit is moved to this one (the release follows the tag's name).
# git writes "To https://..." to stderr, which PowerShell 5.1 turns into an error while ErrorActionPreference is
# Stop (and the run stops before the release is made), so its output is caught and shown instead.
& $Git -C $root tag -f $tag $commit | Out-Null
$tagPush = $null
$old = $ErrorActionPreference
$ErrorActionPreference = 'Continue'
try { $tagPush = & $Git -C $root push --force origin $tag 2>&1 | ForEach-Object { "$_" }; $tagCode = $LASTEXITCODE }
finally { $ErrorActionPreference = $old }
if ($tagCode) { throw "Couldn't push tag ${tag}:`n$($tagPush -join "`n")" }
$notesFile = Join-Path $stage 'notes.md'
[IO.File]::WriteAllText($notesFile, ($(if ($Notes.Trim()) { $Notes.Trim() } else { "ForgeControl $version" }) + "`n"), (New-Object Text.UTF8Encoding($false)))
$assets = @(
    "$exe#ForgeControl-Setup.exe",
    "$(Join-Path $stage 'latest.json')#latest.json",
    "$(Join-Path $stage 'latest.json.sig')#latest.json.sig",
    "$slicerSource#ForgeControl-Slicer-source.zip"
)

# gh writes to stderr as well (and PowerShell 5.1 turns that into an error while ErrorActionPreference is Stop),
# so its output is caught and shown instead of stopping the script.
function Invoke-Gh([string[]]$ghArgs) {
    $old = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        $text = & $Gh @ghArgs 2>&1 | ForEach-Object { "$_" }
        $code = $LASTEXITCODE
    }
    finally { $ErrorActionPreference = $old }
    [pscustomobject]@{ Code = $code; Text = ($text -join "`n") }
}

$exists = $null
$headers = @{ 'User-Agent' = 'ForgeControl-release' }
try { $exists = Invoke-RestMethod -UseBasicParsing -Headers $headers "https://api.github.com/repos/$Repo/releases/tags/$tag" } catch { $exists = $null }

if ($exists) {
    Write-Host "Release $tag is already on GitHub: replacing its files..."
    $r = Invoke-Gh (@('release', 'upload', $tag, '-R', $Repo, '--clobber') + $assets)
    if ($r.Text) { Write-Host $r.Text }
    if ($r.Code) { throw "gh release upload failed; the release may be incomplete." }
} else {
    Write-Host "Creating GitHub release $tag..."
    $flags = @()
    if ($version -match '(alpha|beta|rc)') { $flags += '--prerelease' }
    $r = Invoke-Gh (@('release', 'create', $tag, '-R', $Repo, '--target', $commit, '--title', "ForgeControl $version", '--notes-file', $notesFile) + $assets + $flags)
    if ($r.Text) { Write-Host $r.Text }
    if ($r.Code) { throw "gh release create failed; nothing was published." }
}

# Read it back the way the app does: the API, then the signed latest.json, then the setup's size.
Write-Host "Checking the release on GitHub..."
# The API can say "not found" for a few seconds after the release is made, so it is asked again.
$api = $null
for ($i = 1; $i -le 12; $i++) {
    try {
        $api = Invoke-RestMethod -UseBasicParsing -Headers @{ 'User-Agent' = 'ForgeControl-release' } "https://api.github.com/repos/$Repo/releases/tags/$tag"
        break
    } catch { Start-Sleep 5 }
}
if (-not $api) { throw "GitHub didn't answer for $tag; check the release by hand." }
if ($api.tag_name -ne $tag) { throw "GitHub answers with tag $($api.tag_name), not $tag." }
$setup = $api.assets | Where-Object { $_.name -eq 'ForgeControl-Setup.exe' }
$man = $api.assets | Where-Object { $_.name -eq 'latest.json' }
$sig = $api.assets | Where-Object { $_.name -eq 'latest.json.sig' }
foreach ($a in @($setup, $man, $sig)) { if (-not $a) { throw "The release has no $(if ($a -eq $setup) { 'ForgeControl-Setup.exe' } else { 'signed latest.json' }); the app would not offer it." } }
$src = $api.assets | Where-Object { $_.name -eq 'ForgeControl-Slicer-source.zip' }
if (-not $src -or $src.size -ne (Get-Item $slicerSource).Length) { throw "The release doesn't have the slicer's whole source code; run this again." }
if ($setup.size -ne $size) { throw "The release's setup is $($setup.size) bytes, not $size; the app would not offer it." }
$check = Join-Path $stage 'check'
New-Item -ItemType Directory -Force $check | Out-Null
Invoke-WebRequest -UseBasicParsing $man.browser_download_url -OutFile (Join-Path $check 'latest.json')
Invoke-WebRequest -UseBasicParsing $sig.browser_download_url -OutFile (Join-Path $check 'latest.json.sig')
dotnet run --project $signer -v q -- verify $public (Join-Path $check 'latest.json')
if ($LASTEXITCODE) { throw "The release's latest.json doesn't verify against the release key." }
$back = Get-Content (Join-Path $check 'latest.json') -Raw -Encoding UTF8 | ConvertFrom-Json   # UTF-8: Windows PowerShell 5.1 reads it as ANSI otherwise (an arrow in the notes then fails this check)
if ("$($back.version)" -ne $version -or "$($back.sha256)" -ne $hash -or "$($back.size)" -ne "$size") {
    throw "The release's latest.json says $($back.version) $($back.sha256) $($back.size), not $version $hash $size."
}
if ("$($back.notes)".Trim() -ne $Notes.Trim()) { throw "The release's notes don't match -Notes. Fix the release's body or latest.json." }

if ($UpdateServer) {
    # A one-shot scheduled task runs the setup as the signed-in user: a setup started from an agent session can't
    # close and replace the running copy. It waits for the setup to leave, then checks the installed version.
    $task = 'ForgeControl update once'
    $install = Join-Path $env:LOCALAPPDATA 'Programs\ForgeControl\ForgeControl.exe'
    Write-Host "Updating this PC (the server) to $version..."
    & cmd /c "schtasks /delete /tn `"$task`" /f 2>nul" | Out-Null
    & schtasks /create /tn $task /tr "`"$exe`" --update" /sc once /st 00:00 /it /f | Out-Null
    if ($LASTEXITCODE) { throw "Couldn't create the one-shot update task." }
    & schtasks /run /tn $task | Out-Null
    if ($LASTEXITCODE) { throw "Couldn't start the one-shot update task." }
    Start-Sleep 5
    # The old copy waits while the Slicer tab has unsaved work (it shows a line in its update bar and writes
    # %LOCALAPPDATA%\ForgeControl\update-waiting-slicer.txt): say so, and give up after 10 minutes with that reason
    # (ending the setup so the old copy stops waiting too). Without that wait the install gets 3 minutes.
    $waitFile = Join-Path $env:LOCALAPPDATA 'ForgeControl\update-waiting-slicer.txt'
    $started = Get-Date
    $waitingSince = $null
    while ($true) {
        $setup = @(Get-Process | Where-Object { $_.ProcessName -like 'ForgeControl-Setup*' })
        if ($setup.Count -eq 0) { break }
        if (Test-Path $waitFile) {
            if (-not $waitingSince) {
                $waitingSince = Get-Date
                Write-Host 'Waiting for the slicer: this PC has unsaved work in its Slicer tab. Save or close it there; the update installs as soon as you do.'
            } elseif (((Get-Date) - $waitingSince).TotalSeconds -ge 600) {
                & cmd /c "schtasks /end /tn `"$task`" 2>nul" | Out-Null
                & cmd /c "schtasks /delete /tn `"$task`" /f 2>nul" | Out-Null
                $setup | ForEach-Object { try { Stop-Process -Id $_.Id -Force -ErrorAction Stop } catch { } }
                throw "Gave up updating this PC after 10 minutes: the update was still waiting for the slicer. Save or close your work in the Slicer tab on this PC, then publish (or run the setup) again."
            }
        } elseif (((Get-Date) - $started).TotalSeconds -ge 180) { break }
        Start-Sleep 2
    }
    & cmd /c "schtasks /delete /tn `"$task`" /f 2>nul" | Out-Null
    if (Test-Path $install) {
        $now = (Get-Item $install).VersionInfo.ProductVersion
        if ($now -ne $version) { throw "This PC runs $now, not ${version}: the update didn't install." }
        Write-Host "This PC now runs $now."
    } else { Write-Warning "No installed copy at $install; check its version by hand." }
}
Remove-Item $stage -Recurse -Force
Write-Host "Done: ForgeControl $version is on GitHub. Servers and single PCs offer it within a day (or Settings -> Startup & updates -> Check now). Download: https://github.com/$Repo/releases/latest"
