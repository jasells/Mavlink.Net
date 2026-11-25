<#
.SYNOPSIS
    Phase 0 only: generates upstream MAVLink common.xml as legacy single-file C# into
    src/MavLink.Net/Generated, using stock pymavlink from PyPI.

.DESCRIPTION
    A temporary stand-in until the split-layout generator (Phase 2) and the CodeGen package (Phase 3)
    exist. The output is not committed (see .gitignore): it includes pymavlink's C# templates
    (MavlinkUtil/MavlinkCRC/MavlinkParse), which are not MIT, and Phase 1 replaces them in core.

    Uses the message_definitions bundled in the pymavlink wheel, so the dialect is upstream common.xml
    at that pymavlink release -- never a patched copy.

.PARAMETER Python
    The Python 3 interpreter. Default: the first of 'py -3', 'python3', 'python' that runs.

.PARAMETER PymavlinkSpec
    pip requirement for pymavlink. Pin it for reproducible output, e.g. 'pymavlink==2.4.43'.
#>
[CmdletBinding()]
param(
    [string] $Python,
    [string] $PymavlinkSpec = 'pymavlink'
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$venv = Join-Path $repo 'obj\pymavlink-venv'
$outDir = Join-Path $repo 'src\MavLink.Net\Generated'
$staging = Join-Path $repo 'obj\mavgen-staging'

function Find-Python {
    foreach ($candidate in @(@('py', '-3'), @('python3'), @('python'))) {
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

if (-not (Test-Path (Join-Path $venv 'Scripts\python.exe')) -and -not (Test-Path (Join-Path $venv 'bin/python'))) {
    Write-Host "Creating venv at $venv"
    & $pyExe @pyArgs -m venv $venv
    if ($LASTEXITCODE) { throw 'venv creation failed' }
}
$vpy = if (Test-Path (Join-Path $venv 'Scripts\python.exe')) { Join-Path $venv 'Scripts\python.exe' } else { Join-Path $venv 'bin/python' }

# --disable-pip-version-check: its stderr notice becomes a terminating error under redirection in PS 5.1.
& $vpy -m pip install --quiet --disable-pip-version-check --upgrade $PymavlinkSpec
if ($LASTEXITCODE) { throw 'pip install failed' }

# Single quotes inside: Windows PowerShell 5.1 drops embedded double quotes when calling native exes.
$info = & $vpy -c 'import os, pymavlink; from importlib.metadata import version; print(version(''pymavlink'')); print(os.path.join(os.path.dirname(pymavlink.__file__), ''message_definitions'', ''v1.0'', ''common.xml''))'
$pymavlinkVersion = $info[0]; $commonXml = $info[1]
if (-not (Test-Path $commonXml)) { throw "common.xml not found in the pymavlink package: $commonXml" }

Remove-Item -Recurse -Force $staging -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force $staging | Out-Null

Write-Host "pymavlink $pymavlinkVersion -> C# (legacy layout) from $commonXml"
# The CS generator treats --output as a directory.
$outArg = '--output=' + $staging
& $vpy -m pymavlink.tools.mavgen --lang=CS --wire-protocol=2.0 $outArg $commonXml
if ($LASTEXITCODE) { throw 'mavgen failed' }

New-Item -ItemType Directory -Force $outDir | Out-Null
Get-ChildItem $outDir | Remove-Item -Recurse -Force
Get-ChildItem $staging -Recurse -File -Filter *.cs | Copy-Item -Destination $outDir
"// pymavlink $pymavlinkVersion, upstream common.xml, wire protocol 2.0, legacy C# layout. Phase 0 temporary output." |
    Set-Content -Encoding utf8 (Join-Path $outDir 'GENERATED-BY.txt')

Get-ChildItem $outDir | ForEach-Object { '{0,10:N0}  {1}' -f $_.Length, $_.Name }
