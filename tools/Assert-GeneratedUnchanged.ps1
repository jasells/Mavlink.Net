<#
.SYNOPSIS
    Fails the build if regenerating the MAVLink dialect code changed anything under a Generated folder or
    in the golden vectors (tests/vectors), which are regenerated with the code.
.DESCRIPTION
    Run after:  dotnet build -p:MavlinkForceRegenerate=true
    Checks modified, deleted and new (untracked) files under every */Generated/ folder and tests/vectors/.
    Relies on .gitattributes checking both out as LF, which is what the generator writes.
.EXAMPLE
    pwsh -File tools/Assert-GeneratedUnchanged.ps1
#>
[CmdletBinding()]
param(# Repo root; defaults to the repository containing the current directory.
    [string]$RepoRoot = (git rev-parse --show-toplevel),

    # Paths to check. The default matches every Generated folder at any depth, and the golden vectors.
    # Glob magic matters: a plain 'src/*/Generated' pathspec matches no files at all, so would always pass.
    [string[]]$Pathspec = @(':(glob)**/Generated/**', ':(glob)tests/vectors/*.v2.json'))

$ErrorActionPreference = 'Stop'

# core.safecrlf=false: don't print "LF will be replaced by CRLF" to stderr, which Windows
# PowerShell can turn into a terminating error.
$git = @('-C', $RepoRoot, '-c', 'core.safecrlf=false')

# --untracked-files=all lists each new file, not just its new folder.
$status = git @git status --porcelain --untracked-files=all -- @Pathspec
if ($LASTEXITCODE -ne 0) { throw "git status failed with exit code $LASTEXITCODE." }

if (-not $status) {
    Write-Host 'Generated code and golden vectors match the committed files.'
    exit 0
}

Write-Host 'Regenerating changed these generated files or vectors (?? = new, M = modified, D = deleted):'
$status | ForEach-Object { Write-Host "  $_" }

# For tracked files, show what changed (first 200 lines) to help find the cause.
Write-Host ''
git @git --no-pager diff --stat -- @Pathspec
git @git --no-pager diff -- @Pathspec | Select-Object -First 200 | ForEach-Object { Write-Host $_ }

Write-Host ''
Write-Host '##[error]This machine does not reproduce the committed generated code or vectors. Check the Python version, line endings (.gitattributes), and generator changes, or regenerate and commit the output.'
exit 1
