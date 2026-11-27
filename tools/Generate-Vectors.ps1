<#
.SYNOPSIS
    Regenerates the golden test vectors in tests/vectors from the pinned pymavlink and mavlink submodules.

.DESCRIPTION
    Runs pymavlink's tools/mavgen_vectors.py (external/pymavlink) over every dialect XML this repo
    generates C# for, writing tests/vectors/<dialect>.v2.json. The vectors are committed; tests need no
    Python. Run this when the XML pin or the generator changes: each vector file records the XML hash,
    and a test fails while it no longer matches the hash in the generated code's MavlinkBuildInfo.

    Needs Python 3 (no packages). Finds it the same way MavLink.Net.CodeGen does, or pass -Python.
#>
[CmdletBinding()]
param(
    [string] $Python
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$definitions = Join-Path $repo 'external\mavlink\message_definitions\v1.0'
$output = Join-Path $repo 'tests\vectors'

# Every dialect generated in this repo: core (minimal, standard, common), Development, ArduPilot.
$dialects = 'minimal', 'standard', 'common', 'development',
            'ardupilotmega', 'uAvionix', 'icarous', 'loweheiser', 'cubepilot', 'csAirLink'

if (-not $Python) {
    $candidates = @('py', 'python3', 'python') + @(
        Get-ChildItem (Join-Path $env:LOCALAPPDATA 'Programs\Python') -Directory -Filter 'Python3*' -ErrorAction SilentlyContinue |
            Sort-Object Name -Descending | ForEach-Object { Join-Path $_.FullName 'python.exe' })
    foreach ($c in $candidates) {
        $exe = $c; $pre = @(); if ($c -eq 'py') { $pre = @('-3') }
        if (-not (Get-Command $exe -ErrorAction SilentlyContinue)) { continue }
        # try/catch: Windows PowerShell turns a native stderr line into a terminating error under
        # 'Stop', and the Windows Store 'python3' alias writes one instead of running.
        try { $v = & $exe @pre -c 'import sys; print(sys.version_info[0])' 2>$null } catch { continue }
        if ($LASTEXITCODE -eq 0 -and "$v".Trim() -eq '3') { $Python = $exe; $prefix = $pre; break }
    }
    if (-not $Python) { throw 'Python 3 not found. Install it or pass -Python.' }
}

$env:PYTHONPATH = Join-Path $repo 'external'
$xml = $dialects | ForEach-Object { Join-Path $definitions "$_.xml" }
& $Python @prefix -m pymavlink.tools.mavgen_vectors --output $output @xml 2>&1 |
    Where-Object { "$_" -match '^Wrote ' -or "$_" -match 'rror' } | ForEach-Object { Write-Host $_ }
if ($LASTEXITCODE) { throw 'mavgen_vectors failed' }
