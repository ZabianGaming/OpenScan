<#
.SYNOPSIS
Builds an OpenScan release and publishes only the files that changed since the previous release.

.DESCRIPTION
1. Publishes the WPF app (multi-file, self-contained, win-x64) and the root launcher into a staging folder laid out
   like an install: OpenScan.exe, .openscan-launch-target, app\...
2. Compares every file's SHA-256 with the previous release's openscan-manifest.json. Unchanged files keep the tag of
   the release that already holds them; new or changed files get the new tag.
3. Writes openscan-manifest.json and openscan-files.zip (changed files only; everything for the first release) and,
   unless -DryRun, creates the GitHub release v<OpenScanVersion> with both assets.

The version comes from NAPS2.Setup\targets\OpenScanVersion.props.

.EXAMPLE
.\tools\Release-OpenScan.ps1 -Notes "Fixed scanning on some HP printers." -DryRun
#>
[CmdletBinding()]
param(
    [string] $Notes = "",
    [switch] $DryRun,
    # Compare against this manifest instead of downloading the latest release's (e.g. for determinism checks).
    [string] $PreviousManifest,
    [string] $Repo = "ZabianGaming/OpenScan",
    [string] $Runtime = "win-x64"
)

$ErrorActionPreference = "Stop"
Set-StrictMode -Version 3
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

$repoRoot = Split-Path -Parent $PSScriptRoot

function Get-Dotnet {
    $candidates = @("dotnet", (Join-Path $env:LOCALAPPDATA "OpenScan\dotnet\dotnet.exe"))
    foreach ($candidate in $candidates) {
        try {
            $sdks = & $candidate --list-sdks
            if ($sdks -match "^11\.") { return $candidate }
        } catch { }
    }
    throw "The .NET 11 SDK was not found."
}

# Runs a native command whose failure is expected/handled (e.g. no release yet), returning its exit code.
# Windows PowerShell 5.1 turns native stderr into terminating errors under ErrorActionPreference=Stop.
function Invoke-Quiet([string] $exe, [string[]] $arguments) {
    $saved = $ErrorActionPreference
    $ErrorActionPreference = "Continue"
    try {
        & $exe @arguments *> $null
        return $LASTEXITCODE
    } finally {
        $ErrorActionPreference = $saved
    }
}

function Invoke-Checked([string] $exe, [string[]] $arguments) {
    & $exe @arguments
    if ($LASTEXITCODE -ne 0) { throw "$exe $($arguments -join ' ') failed with exit code $LASTEXITCODE" }
}

# Release builds must not embed the commit ID, or every commit changes every assembly and updates re-download them.
# Only our own commit counts: the .NET runtime's DLLs carry Microsoft's (fixed) build commit, which is fine.
function Assert-NoCommitInVersions([string] $folder, [string] $commit) {
    if ($commit.Length -lt 7) { throw "Couldn't read the current commit ID." }
    $short = $commit.Substring(0, 7).ToLowerInvariant()
    $root = (Resolve-Path $folder).Path.TrimEnd('\') + '\'
    foreach ($file in Get-ChildItem -Path $folder -Recurse -File -Include *.dll, *.exe) {
        $productVersion = $file.VersionInfo.ProductVersion
        if ($productVersion -and $productVersion.ToLowerInvariant().Contains($short)) {
            $rel = $file.FullName.Substring($root.Length)
            throw "$rel has commit-specific version '$productVersion'; release builds must not include the commit ID."
        }
    }
    # Our own binaries may also carry the ID elsewhere (assembly metadata, generated constants), as ASCII or UTF-16.
    $latin1 = [Text.Encoding]::GetEncoding(28591)
    $utf16 = ($short.ToCharArray() | ForEach-Object { "$_`0" }) -join ""
    foreach ($file in Get-ChildItem -Path $folder -Recurse -File -Include NAPS2*.dll, NAPS2*.exe, OpenScan.exe) {
        $text = $latin1.GetString([IO.File]::ReadAllBytes($file.FullName)).ToLowerInvariant()
        if ($text.Contains($short) -or $text.Contains($utf16)) {
            $rel = $file.FullName.Substring($root.Length)
            throw "$rel contains the commit ID $short; release builds must not include the commit ID."
        }
    }
}

$deterministic = @("-p:IncludeSourceRevisionInInformationalVersion=false", "-p:DebugType=None", "-p:DebugSymbols=false")

# --- Version ---
[xml] $props = Get-Content (Join-Path $repoRoot "NAPS2.Setup\targets\OpenScanVersion.props")
$version = ($props.Project.PropertyGroup.OpenScanVersion | Out-String).Trim()
$tag = "v$version"
Write-Host "OpenScan $version ($tag)"

$commit = $null
if (-not $DryRun) {
    if ((Invoke-Quiet "gh" @("release", "view", $tag, "--repo", $Repo)) -eq 0) { throw "Release $tag already exists. Bump OpenScanVersion first." }
    # The tag must point at exactly the code being built, so require a clean, pushed commit.
    if (git -C $repoRoot status --porcelain) { throw "Commit or stash your changes before releasing." }
    $commit = (git -C $repoRoot rev-parse HEAD).Trim()
    if (-not (git -C $repoRoot branch -r --contains $commit)) { throw "Push $commit to origin before releasing." }
}

# --- Previous manifest (resolved before building so a GitHub problem fails fast) ---
$work = Join-Path $repoRoot ".openscan-release\$version"
if (Test-Path $work) { Remove-Item -Recurse -Force $work }
New-Item -ItemType Directory -Force $work | Out-Null
$previous = @{}
$prevPath = $null
if ($PreviousManifest) {
    if (-not (Test-Path $PreviousManifest)) { throw "Previous manifest not found: $PreviousManifest" }
    $prevPath = $PreviousManifest
} else {
    # Tell "no releases yet" apart from an auth/network error: only the former may produce a full release.
    $saved = $ErrorActionPreference
    $ErrorActionPreference = "Continue"
    try {
        $count = & gh release list --repo $Repo --exclude-drafts --exclude-pre-releases --limit 1 --json tagName --jq length 2>&1
        $listExit = $LASTEXITCODE
    } finally {
        $ErrorActionPreference = $saved
    }
    if ($listExit -ne 0) { throw "Couldn't list releases for ${Repo}: $count" }
    if ("$count".Trim() -ne "0") {
        $prevDir = Join-Path $work "previous"
        New-Item -ItemType Directory -Force $prevDir | Out-Null
        $downloadExit = Invoke-Quiet "gh" @("release", "download", "--repo", $Repo, "--pattern", "openscan-manifest.json",
            "--dir", $prevDir)
        $prevPath = Join-Path $prevDir "openscan-manifest.json"
        if ($downloadExit -ne 0 -or -not (Test-Path $prevPath)) {
            throw "Couldn't download openscan-manifest.json from the latest release of $Repo."
        }
    }
}
if ($prevPath) {
    $prev = Get-Content -Raw $prevPath | ConvertFrom-Json
    Write-Host "Comparing with previous release $($prev.version)"
    foreach ($f in $prev.files) { $previous[$f.path.ToLowerInvariant()] = $f }
} else {
    Write-Host "No previous release; this release contains every file."
}

# --- Publish into an install-shaped staging folder ---
$stage = Join-Path $work "stage"
New-Item -ItemType Directory -Force $stage | Out-Null

$dotnet = Get-Dotnet
Invoke-Checked $dotnet (@("publish", (Join-Path $repoRoot "NAPS2.App.Wpf"), "-c", "Release", "-r", $Runtime,
    "-p:PublishSingleFile=false", "-p:OpenScanRelease=true", "-o", (Join-Path $stage "app")) + $deterministic)
$launcherOut = Join-Path $work "launcher"
Invoke-Checked $dotnet (@("publish", (Join-Path $repoRoot "OpenScan.Launcher"), "-c", "Release", "-o", $launcherOut) +
    $deterministic)
Copy-Item (Join-Path $launcherOut "OpenScan.exe") (Join-Path $stage "OpenScan.exe")
[IO.File]::WriteAllText((Join-Path $stage ".openscan-launch-target"), "app\NAPS2.exe")
Assert-NoCommitInVersions $stage (git -C $repoRoot rev-parse HEAD).Trim()

# --- Hash and assign release tags ---
$stageFull = (Resolve-Path $stage).Path.TrimEnd('\') + '\'
$files = New-Object System.Collections.Generic.List[object]
$changed = New-Object System.Collections.Generic.List[string]
$added = 0
foreach ($item in Get-ChildItem -Recurse -File $stage | Sort-Object FullName) {
    $rel = $item.FullName.Substring($stageFull.Length).Replace('\', '/')
    $sha = (Get-FileHash -Algorithm SHA256 $item.FullName).Hash.ToLowerInvariant()
    $old = $previous[$rel.ToLowerInvariant()]
    if ($old -and $old.sha256 -eq $sha) {
        $release = $old.release
    } else {
        $release = $tag
        $changed.Add($rel)
        if (-not $old) { $added++ }
    }
    $files.Add([ordered]@{ path = $rel; sha256 = $sha; size = $item.Length; release = $release })
}
$currentPaths = @{}
foreach ($f in $files) { $currentPaths[$f.path.ToLowerInvariant()] = $true }
$removed = @($previous.Keys | Where-Object { -not $currentPaths.ContainsKey($_) })

$manifest = [ordered]@{ version = $version; rid = $Runtime; files = $files.ToArray() }
$manifestPath = Join-Path $work "openscan-manifest.json"
[IO.File]::WriteAllText($manifestPath, ($manifest | ConvertTo-Json -Depth 5), (New-Object Text.UTF8Encoding $false))
# The installed copy lets the app know its own version and file hashes.
Copy-Item $manifestPath (Join-Path $stage "openscan-manifest.json")

# --- Zip the changed files ---
$zipPath = Join-Path $work "openscan-files.zip"
$zip = [IO.Compression.ZipFile]::Open($zipPath, [IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($rel in $changed) {
        [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, (Join-Path $stage $rel), $rel,
            [IO.Compression.CompressionLevel]::Optimal) | Out-Null
    }
    if ($previous.Count -eq 0) {
        # First release: unzipping it gives a complete install, including its manifest.
        [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $manifestPath, "openscan-manifest.json",
            [IO.Compression.CompressionLevel]::Optimal) | Out-Null
    }
} finally {
    $zip.Dispose()
}

$zipMb = "{0:0.0}" -f ((Get-Item $zipPath).Length / 1MB)
Write-Host ""
Write-Host "Files: $($files.Count) total, $($changed.Count) changed ($added added), $($removed.Count) removed"
Write-Host "openscan-files.zip: $zipMb MB"
if ($changed.Count -le 25) { $changed | ForEach-Object { Write-Host "  $_" } }
Write-Host "Output: $work"

if ($DryRun) {
    Write-Host "Dry run: no release created."
    exit 0
}

if ($previous.Count -gt 0) {
    $Notes = ($Notes.TrimEnd() + "`n`n**New install?** This release's zip contains only changed files. Download " +
        "openscan-files.zip from the first release (v1.0.0), extract it, and run OpenScan.exe; it updates itself.").TrimStart()
}
$notesFile = Join-Path $work "notes.md"
[IO.File]::WriteAllText($notesFile, $Notes, (New-Object Text.UTF8Encoding $false))
Invoke-Checked "gh" @("release", "create", $tag, $zipPath, $manifestPath, "--repo", $Repo, "--target", $commit,
    "--title", "OpenScan $version", "--notes-file", $notesFile)
Write-Host "Published $tag"
exit 0
