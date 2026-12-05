<#
.SYNOPSIS
    Cuts a new version of Build Ledger: sets the version, dates the changelog, runs the tests, commits and tags.

.DESCRIPTION
    1. Write what changed under "## [Unreleased]" in CHANGELOG.md.
    2. ./release.ps1 0.2.0 prepares the release commit and the tag v0.2.0 locally.
    3. Add -Push to push both. GitHub then builds BuildLedger.exe and publishes the release
       (.github/workflows/release.yml), and every copy of Build Ledger offers the update.

.EXAMPLE
    ./release.ps1 0.2.0 -Push
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory, Position = 0)]
    [ValidatePattern('^\d+\.\d+\.\d+$')]
    [string]$Version,
    [switch]$Push,
    [switch]$SkipTests,
    # Commit message for the release commit (default: "Release vX.Y.Z").
    [string]$Message
)

$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$tag = "v$Version"

# git and dotnet report progress on stderr, which Windows PowerShell 5.1 can turn into errors.
# Show their output and judge them by exit code only.
function Invoke-Native {
    $exe, $rest = $args
    $saved = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try { & $exe @rest 2>&1 | ForEach-Object { "$_" } | Out-Host }
    finally { $ErrorActionPreference = $saved }
    if ($LASTEXITCODE -ne 0) { throw "$exe $($rest -join ' ') failed (exit code $LASTEXITCODE)." }
}

# --- preconditions ------------------------------------------------------------------------------
$branch = (git.exe rev-parse --abbrev-ref HEAD).Trim()
if ($branch -ne 'main') { throw "Release from main (you are on '$branch')." }
$dirty = @(git.exe status --porcelain | Where-Object { $_ -notmatch 'CHANGELOG\.md$' })
if ($dirty.Count -gt 0) { throw "Commit or stash these changes first:`n$($dirty -join "`n")" }
if (git.exe tag --list $tag) { throw "The tag $tag already exists." }

# --- version ------------------------------------------------------------------------------------
$propsPath = Join-Path $PSScriptRoot 'Directory.Build.props'
$props = [System.IO.File]::ReadAllText($propsPath)
$current = [regex]::Match($props, '<Version>([^<]+)</Version>').Groups[1].Value
if ([version]$Version -lt [version]$current) { throw "$Version is older than the current version $current." }
if ($Version -ne $current) {
    $props = [regex]::Replace($props, '<Version>[^<]+</Version>', "<Version>$Version</Version>")
    [System.IO.File]::WriteAllText($propsPath, $props)
    Write-Host "Version: $current -> $Version"
}

# --- changelog: "## [Unreleased]" becomes "## [x.y.z] - date" ------------------------------------
$changelogPath = Join-Path $PSScriptRoot 'CHANGELOG.md'
$changelog = [System.IO.File]::ReadAllText($changelogPath)
if ($changelog -notmatch ('(?m)^##\s+\[?v?' + [regex]::Escape($Version) + '\]?(\s|$)')) {
    $m = [regex]::Match($changelog, '(?ms)^## \[Unreleased\][ \t]*\r?\n(.*?)(?=^## |\z)')
    if (-not $m.Success -or -not $m.Groups[1].Value.Trim()) {
        throw 'Write what changed under "## [Unreleased]" in CHANGELOG.md first.'
    }
    $nl = if ($changelog.Contains("`r`n")) { "`r`n" } else { "`n" }
    $date = Get-Date -Format 'yyyy-MM-dd'
    $changelog = $changelog.Substring(0, $m.Index) + "## [Unreleased]$nl$nl## [$Version] - $date$nl" +
        $m.Groups[1].Value + $changelog.Substring($m.Index + $m.Length)
    [System.IO.File]::WriteAllText($changelogPath, $changelog)
    Write-Host "CHANGELOG.md: Unreleased -> $Version"
}
& (Join-Path $PSScriptRoot 'build\release-notes.ps1') -Version $Version -Check

# --- tests --------------------------------------------------------------------------------------
if (-not $SkipTests) {
    try { Invoke-Native dotnet test (Join-Path $PSScriptRoot 'BuildLedger.sln') -c Release }
    catch { throw 'Tests failed; nothing was committed or tagged.' }
}

# --- commit, tag, push --------------------------------------------------------------------------
if (-not $Message) { $Message = "Release $tag" }
Invoke-Native git.exe add Directory.Build.props CHANGELOG.md
if (git.exe diff --cached --name-only) { Invoke-Native git.exe commit -m $Message }
Invoke-Native git.exe tag -a $tag -m "Build Ledger $Version"

if ($Push) {
    Invoke-Native git.exe push origin main
    Invoke-Native git.exe push origin $tag
    Write-Host ''
    Write-Host "Pushed $tag. GitHub is building the release now:" -ForegroundColor Green
    Write-Host '  https://github.com/mugen89/Build-Ledger/actions'
}
else {
    Write-Host ''
    Write-Host "Tagged $tag locally. To publish it:" -ForegroundColor Green
    Write-Host "  git push origin main; git push origin $tag"
}
