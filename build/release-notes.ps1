<#
.SYNOPSIS
    Writes the GitHub release notes for a version: its CHANGELOG.md section plus install and update help.

.DESCRIPTION
    The app shows the part above "<!-- end of changes -->" in Settings > About & updates before you install.

.EXAMPLE
    ./build/release-notes.ps1 -Version 0.2.0 -Output artifacts/release-notes.md

.EXAMPLE
    ./build/release-notes.ps1 -Version 0.2.0 -Check
    Only checks that CHANGELOG.md has a non-empty section for 0.2.0.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [ValidatePattern('^\d+\.\d+\.\d+$')]
    [string]$Version,
    [string]$Output,
    [switch]$Check
)

$ErrorActionPreference = 'Stop'
$changelog = Join-Path $PSScriptRoot '..\CHANGELOG.md'
$lines = [System.IO.File]::ReadAllLines((Resolve-Path $changelog).Path)

$heading = '^##\s+\[?v?' + [regex]::Escape($Version) + '\]?(\s|$)'
$start = -1
for ($i = 0; $i -lt $lines.Length; $i++) {
    if ($lines[$i] -match $heading) { $start = $i; break }
}
if ($start -lt 0) { throw "CHANGELOG.md has no '## [$Version]' section." }

$end = $lines.Length
for ($j = $start + 1; $j -lt $lines.Length; $j++) {
    if ($lines[$j] -match '^##\s') { $end = $j; break }
}
$body = ''
if ($end - 1 -ge $start + 1) { $body = ($lines[($start + 1)..($end - 1)] -join "`n").Trim() }
if (-not $body) { throw "The '## [$Version]' section of CHANGELOG.md is empty." }

if ($Check) {
    Write-Host "CHANGELOG.md has notes for $Version."
    return
}

$footer = @'
<!-- end of changes -->

---

**Install:** download `BuildLedger.exe`, put it in any writable folder and run it. Your work is stored next to it in `Data\`, `Vault\` and `Backups\`.

**Update:** Build Ledger looks for new versions once a day and in **Settings > About & updates**. One click backs up your database, swaps the exe and restarts. Updating by hand works too: replace `BuildLedger.exe` and keep the folders next to it.

| File | What it is |
|---|---|
| `BuildLedger.exe` | Portable and self-contained, no .NET needed. Pick this one. |
| `BuildLedger-fd.exe` | Small, but needs the [.NET 9 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/9.0). |
| `SHA256SUMS.txt` | Checksums; the updater verifies downloads against them. |
'@

$text = $body + "`n`n" + $footer.Replace("`r`n", "`n") + "`n"
if ($Output) {
    $path = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Output)
    $dir = Split-Path $path -Parent
    if ($dir) { New-Item -ItemType Directory -Force $dir | Out-Null }
    [System.IO.File]::WriteAllText($path, $text)
    Write-Host "Release notes written to $path"
}
else {
    $text
}
