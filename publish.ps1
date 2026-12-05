<#
.SYNOPSIS
    Builds a portable Build Ledger you can copy anywhere (USB stick, cloud folder, another PC).

.DESCRIPTION
    By default produces ONE self-contained BuildLedger.exe (no .NET install needed on the target PC).
    Run the exe from any writable folder: it creates Data\, Vault\ and Backups\ right next to itself.
    Exes built here update themselves from the GitHub releases (Settings > About & updates).

.EXAMPLE
    ./publish.ps1
    Self-contained single file in artifacts\BuildLedger-win-x64\ (~60 MB, runs on any Windows 10/11 x64).

.EXAMPLE
    ./publish.ps1 -FrameworkDependent
    Small single file in artifacts\BuildLedger-win-x64-fd\; needs the .NET 9 Desktop Runtime installed.

.EXAMPLE
    ./publish.ps1 -InstallTo D:\Tools\BuildLedger
    Builds, then puts BuildLedger.exe into your portable folder (even while it is running: restart it to switch).
    Data\, Vault\ and Backups\ in that folder are not touched.

.EXAMPLE
    ./publish.ps1 -Release
    What the release workflow runs: both builds plus SHA256SUMS.txt in artifacts\release\.
#>
[CmdletBinding()]
param(
    [switch]$FrameworkDependent,
    [ValidateSet('win-x64', 'win-arm64', 'win-x86')]
    [string]$Runtime = 'win-x64',
    [string]$Configuration = 'Release',
    [string]$Output,
    # Overrides <Version> from Directory.Build.props (e.g. to test the updater with a fake newer build).
    [ValidatePattern('^\d+\.\d+\.\d+$')]
    [string]$Version,
    [string]$InstallTo,
    [switch]$Zip,
    [switch]$Release
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$project = Join-Path $root 'src\BuildLedger.App\BuildLedger.App.csproj'

function Invoke-Publish([bool]$Fd, [string]$Out) {
    # Only clear our own build output: never touch user data that may have been created by test runs.
    if (Test-Path $Out) {
        Get-ChildItem $Out -File | Where-Object { $_.Extension -in '.exe', '.dll', '.pdb', '.json' } | Remove-Item -Force
    }
    $flavor = if ($Fd) { 'fd' } else { 'sc' }
    $publishArgs = @(
        'publish', $project,
        '-c', $Configuration,
        '-r', $Runtime,
        '-o', $Out,
        '-p:PublishSingleFile=true',
        '-p:DebugType=None',
        '-p:DebugSymbols=false',
        "-p:BuildLedgerFlavor=$flavor"
    )
    if ($Version) { $publishArgs += "-p:Version=$Version" }
    if ($Fd) {
        # Bundle SQLite's native e_sqlite3.dll into the exe too, so the exe works on its own.
        $publishArgs += @('--self-contained', 'false', '-p:IncludeNativeLibrariesForSelfExtract=true')
    }
    else {
        $publishArgs += @(
            '--self-contained', 'true',
            '-p:IncludeNativeLibrariesForSelfExtract=true',
            '-p:EnableCompressionInSingleFile=true'
        )
    }

    $kind = if ($Fd) { 'framework-dependent' } else { 'self-contained' }
    Write-Host "Publishing Build Ledger ($Runtime, $kind)..." -ForegroundColor Cyan
    # Show dotnet's output (kept out of this function's return value) and judge it by exit code only:
    # Windows PowerShell 5.1 can turn a native tool's stderr into errors.
    $saved = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try { & dotnet @publishArgs 2>&1 | ForEach-Object { "$_" } | Out-Host }
    finally { $ErrorActionPreference = $saved }
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE" }

    $exe = Join-Path $Out 'BuildLedger.exe'
    if (-not (Test-Path $exe)) { throw "Publish finished but $exe was not found." }
    $sizeMb = [math]::Round((Get-Item $exe).Length / 1MB, 1)
    Write-Host "Done: $exe ($sizeMb MB)" -ForegroundColor Green
    return $exe
}

if ($Release) {
    # The files a GitHub release carries. The app downloads the one matching its own build
    # and checks it against SHA256SUMS.txt before swapping it in.
    if ($Runtime -ne 'win-x64') { throw 'Release builds are win-x64 (an x64 exe also runs on Windows on Arm).' }
    $releaseDir = Join-Path $root 'artifacts\release'
    if (Test-Path $releaseDir) { Remove-Item $releaseDir -Recurse -Force }
    New-Item -ItemType Directory -Force $releaseDir | Out-Null

    $sc = Invoke-Publish $false (Join-Path $root 'artifacts\BuildLedger-win-x64')
    $fd = Invoke-Publish $true (Join-Path $root 'artifacts\BuildLedger-win-x64-fd')
    Copy-Item $sc (Join-Path $releaseDir 'BuildLedger.exe')
    Copy-Item $fd (Join-Path $releaseDir 'BuildLedger-fd.exe')

    $lines = foreach ($name in 'BuildLedger.exe', 'BuildLedger-fd.exe') {
        $hash = (Get-FileHash (Join-Path $releaseDir $name) -Algorithm SHA256).Hash.ToLowerInvariant()
        "$hash  $name"
    }
    [System.IO.File]::WriteAllText((Join-Path $releaseDir 'SHA256SUMS.txt'), (($lines -join "`n") + "`n"))
    Write-Host ''
    Write-Host "Release files in $releaseDir" -ForegroundColor Green
    Get-ChildItem $releaseDir | ForEach-Object { Write-Host ("  {0,-20} {1,8:N1} MB" -f $_.Name, ($_.Length / 1MB)) }
    return
}

if (-not $Output) {
    $suffix = if ($FrameworkDependent) { '-fd' } else { '' }
    $Output = Join-Path $root "artifacts\BuildLedger-$Runtime$suffix"
}
$exe = Invoke-Publish $FrameworkDependent.IsPresent $Output

if ($Zip) {
    $zipPath = "$Output.zip"
    if (Test-Path $zipPath) { Remove-Item $zipPath -Force }
    # Zip only the program files, never Data\ / Vault\ / Backups\ from a test run.
    $files = Get-ChildItem $Output -File | Where-Object { $_.Extension -in '.exe', '.dll', '.json' }
    Compress-Archive -Path $files.FullName -DestinationPath $zipPath
    Write-Host "Zipped: $zipPath" -ForegroundColor Green
}

if ($InstallTo) {
    New-Item -ItemType Directory -Force $InstallTo | Out-Null
    $target = Join-Path (Resolve-Path $InstallTo) 'BuildLedger.exe'
    if (Test-Path $target) {
        # A running exe can't be overwritten but can be renamed; Build Ledger deletes the .old file on its next start.
        $old = "$target.old"
        if (Test-Path $old) { Remove-Item $old -Force -ErrorAction SilentlyContinue }
        if (Test-Path $old) { $old = "$target.$(Get-Date -Format yyyyMMddHHmmss).old" }
        Move-Item $target $old
    }
    Copy-Item $exe $target
    Write-Host "Installed: $target" -ForegroundColor Green
    Write-Host 'Data\, Vault\ and Backups\ there were left as they are. If Build Ledger is open, restart it to use the new build.'
    return
}

Write-Host ''
Write-Host 'Copy the folder (or just BuildLedger.exe) anywhere writable and run it.'
Write-Host 'Your work is stored next to the exe in Data\ (database), Vault\ (folders + Markdown) and Backups\.'
