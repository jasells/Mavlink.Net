<#
.SYNOPSIS
    Generates the split-layout C# for the dialects built into MavLink.Net core (minimal, standard,
    common) into src/MavLink.Net/Generated, using the pymavlink fork and upstream XML submodules.

.DESCRIPTION
    Stand-in until the Phase 3 CodeGen MSBuild task exists. The output is committed, so building and
    testing need neither Python nor the submodules; run this only when the generator or the XML pin
    changes.

    Inputs:
      external/pymavlink  the public fork (branch mavlink-net/split-layout), imported from source
      external/mavlink    upstream mavlink/mavlink, message_definitions/v1.0/common.xml and its includes

    A venv under obj/pymavlink-venv holds lxml for XML validation; pymavlink itself is not installed.

.PARAMETER Python
    The Python 3 interpreter. Default: the first of 'py -3', 'python3', 'python' that runs, then the
    per-user python.org install location.

.PARAMETER Check
    Generate to a staging folder and compare with the committed files instead of replacing them.
    Exits 1 if anything differs.

.PARAMETER CheckAgainst
    Other dialect XML files to check for message id / MAV_CMD collisions (warnings only).
    Default: upstream all.xml.
#>
[CmdletBinding()]
param(
    [string] $Python,
    [switch] $Check,
    [string[]] $CheckAgainst
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$external = Join-Path $repo 'external'
$pymavlink = Join-Path $external 'pymavlink'
$definitions = Join-Path $external 'mavlink\message_definitions\v1.0'
$rootXml = Join-Path $definitions 'common.xml'
$venv = Join-Path $repo 'obj\pymavlink-venv'
$outDir = Join-Path $repo 'src\MavLink.Net\Generated'
$staging = Join-Path $repo 'obj\mavgen-staging'
if (-not $CheckAgainst) { $CheckAgainst = @(Join-Path $definitions 'all.xml') }

foreach ($p in @((Join-Path $pymavlink 'generator\mavgen_cs_split.py'), $rootXml)) {
    if (-not (Test-Path $p)) { throw "$p not found. Run: git submodule update --init" }
}

function Find-Python {
    $candidates = @(@('py', '-3'), @('python3'), @('python'))
    $userInstalls = Join-Path $env:LOCALAPPDATA 'Programs\Python'
    if (Test-Path $userInstalls) {
        Get-ChildItem $userInstalls -Directory -Filter 'Python3*' | Sort-Object Name -Descending |
            ForEach-Object { $candidates += , @((Join-Path $_.FullName 'python.exe')) }
    }
    foreach ($candidate in $candidates) {
        $exe = $candidate[0]; $rest = @($candidate | Select-Object -Skip 1)
        if (-not (Get-Command $exe -ErrorAction SilentlyContinue)) { continue }
        try {
            $v = & $exe @rest -c 'import sys; print(sys.version_info[0])' 2>$null
            if ($LASTEXITCODE -eq 0 -and "$v".Trim() -eq '3') { return , $candidate }
        } catch { }
    }
    throw 'Python 3 not found. Install it (https://www.python.org/downloads/) or pass -Python.'
}

$py = if ($Python) { , @($Python) } else { Find-Python }
$pyExe = $py[0]; $pyArgs = @($py | Select-Object -Skip 1)

$vpy = Join-Path $venv 'Scripts\python.exe'
if (-not (Test-Path $vpy)) { $vpy = Join-Path $venv 'bin/python' }
if (-not (Test-Path $vpy)) {
    Write-Host "Creating venv at $venv"
    & $pyExe @pyArgs -m venv $venv
    if ($LASTEXITCODE) { throw 'venv creation failed' }
    $vpy = Join-Path $venv 'Scripts\python.exe'
    if (-not (Test-Path $vpy)) { $vpy = Join-Path $venv 'bin/python' }
    # --disable-pip-version-check: its stderr notice becomes a terminating error under redirection in PS 5.1.
    & $vpy -m pip install --quiet --disable-pip-version-check 'lxml>=3.6.0'
    if ($LASTEXITCODE) { throw 'pip install lxml failed' }
}

Remove-Item -Recurse -Force $staging -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force $staging | Out-Null

$pymavlinkCommit = (git -C $pymavlink rev-parse HEAD).Trim()
$pymavlinkDirty = [bool](git -C $pymavlink status --porcelain)
$mavlinkCommit = (git -C (Join-Path $external 'mavlink') rev-parse HEAD).Trim()

# Import pymavlink from the submodule: external/ is the parent of the 'pymavlink' package folder.
$env:PYTHONPATH = $external
$mavgenArgs = @('-m', 'pymavlink.tools.mavgen', '--lang=CS', '--wire-protocol=2.0',
    '--cs-layout=split', '--cs-emit=all', ('--output=' + $staging))
foreach ($x in $CheckAgainst) { $mavgenArgs += @('--cs-check-against', $x) }
$mavgenArgs += $rootXml

Write-Host "mavgen (split) pymavlink $pymavlinkCommit$(if ($pymavlinkDirty) { ' +local changes' }), mavlink $mavlinkCommit"
$log = & $vpy @mavgenArgs 2>&1
$code = $LASTEXITCODE
$log | Where-Object { "$_" -match 'warning|error|Generated' } | ForEach-Object { Write-Host "  $_" }
if ($code) { $log | ForEach-Object { Write-Host $_ }; throw 'mavgen failed' }

# Content hash of the input XML closure (LF-normalised), the same idea as the Phase 3 manifest.
$xmlFiles = Get-ChildItem $definitions -Filter '*.xml' | Where-Object { $_.Name -in @('minimal.xml', 'standard.xml', 'common.xml') } | Sort-Object Name
$sha = [System.Security.Cryptography.SHA256]::Create()
$hashes = foreach ($f in $xmlFiles) {
    $text = [System.IO.File]::ReadAllText($f.FullName) -replace "`r`n", "`n"
    $h = -join ($sha.ComputeHash([System.Text.Encoding]::UTF8.GetBytes($text)) | ForEach-Object { $_.ToString('x2') })
    "//   $($f.Name) sha256 $h"
}

$header = @(
    '// Generated by tools/Generate-Dialects.ps1. Do not edit; regenerate instead.',
    "//   pymavlink $pymavlinkCommit$(if ($pymavlinkDirty) { ' (with uncommitted changes)' }) (github.com/jasells/pymavlink)",
    "//   mavlink   $mavlinkCommit (github.com/mavlink/mavlink)",
    '//   mavgen --lang=CS --wire-protocol=2.0 --cs-layout=split --cs-emit=all common.xml'
) + $hashes
[System.IO.File]::WriteAllText((Join-Path $staging 'GENERATED-BY.txt'), (($header -join "`n") + "`n"))

if ($Check) {
    $diffs = @()
    $staged = Get-ChildItem $staging -File
    foreach ($f in $staged) {
        $committed = Join-Path $outDir $f.Name
        if ($f.Name -eq 'GENERATED-BY.txt') { continue }   # carries commits/dirty state; content is what matters
        if (-not (Test-Path $committed) -or (Get-FileHash $committed).Hash -ne (Get-FileHash $f.FullName).Hash) { $diffs += $f.Name }
    }
    Get-ChildItem $outDir -File -Filter '*.g.cs' -ErrorAction SilentlyContinue |
        Where-Object { -not (Test-Path (Join-Path $staging $_.Name)) } | ForEach-Object { $diffs += "$($_.Name) (stale)" }
    if ($diffs) { Write-Host "Out of date: $($diffs -join ', ')"; exit 1 }
    Write-Host 'Generated code is up to date.'
    exit 0
}

New-Item -ItemType Directory -Force $outDir | Out-Null
Get-ChildItem $outDir -File | Remove-Item -Force
Get-ChildItem $staging -File | Copy-Item -Destination $outDir
Get-ChildItem $outDir | ForEach-Object { '{0,12:N0}  {1}' -f $_.Length, $_.Name }
