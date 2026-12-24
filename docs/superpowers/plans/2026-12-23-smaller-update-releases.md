# Smaller Update Releases Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Make OpenScan release builds independent of the git commit, so an update ships only the files whose code actually changed.

**Architecture:** The release script passes MSBuild properties that drop the commit ID from assembly version text and stop emitting `.pdb` files. A guard in the script refuses to publish if any shipped binary still carries a commit ID, so the problem can't come back silently. The updater itself is unchanged: the manifest diff already handles changed and removed files.

**Tech Stack:** PowerShell 5.1 release script, .NET 11 SDK (`dotnet publish`), `gh` CLI.

**Spec:** This plan's Findings section (no separate design doc; the change is a build-configuration fix).

## Findings

Measured on 2026-12-23 against releases v1.0.0 and v1.0.1:

- **Cause:** the .NET SDK appends the commit ID to every assembly's informational version (`9.0.1+9cb8a92…`). It also embeds a commit-specific Source Link URL in each `.pdb`. Every commit therefore changes every `NAPS2.*` assembly, every `.pdb`, all 92 satellite `*.resources.dll` translation files, and `OpenScan.exe`, even when their code didn't change. That's 113 of 363 files, 4.2 MB.
- **Nothing reads the commit ID:** `AssemblyHelper.Version` uses `AssemblyName.Version` (`9.0.1.0`), not the informational version. NAPS2's own packagers (`NAPS2.Tools/Project/Packaging/*`) already publish with `/p:DebugType=None /p:DebugSymbols=false`.
- **Experiment:** I published with `-p:IncludeSourceRevisionInInformationalVersion=false -p:DebugType=None -p:DebugSymbols=false`.
  - Two builds with different `SourceRevisionId` values were byte-identical across all 352 files.
  - A one-line code change in `NAPS2.Lib` changed exactly one file, `NAPS2.Lib.dll`, which is 1.5 MB zipped.
- **Gain:**
  - A typical update drops from about 113 files and 4.2 MB to the files that actually changed. For a change in the main UI library that's 1 file, about 1.5 MB, roughly a third of the current size. Releases that touch only the launcher or a small project are a few hundred KB.
  - The install loses 9 `.pdb` files, about 1 MB.
  - Release output stops depending on which commit it was built from.
- **One-time cost:** the first release with the fix (v1.0.2) still ships about 104 files, since every version string changes once, and it removes the 9 `.pdb` files from installs. That's about 4 MB, the same as today. Every release after that is small.
- **Trade-off:** without `.pdb` files, error logs show method names but no line numbers. Upstream NAPS2 makes the same choice.

## Global Constraints

- The release script must keep working in Windows PowerShell 5.1. Wrap native commands that may write to stderr in the existing `Invoke-Quiet` helper.
- Apply the same properties to both publishes in the script: `NAPS2.App.Wpf` and `OpenScan.Launcher`.
- Exact properties: `-p:IncludeSourceRevisionInInformationalVersion=false -p:DebugType=None -p:DebugSymbols=false`.
- Don't change the updater, the manifest format, or the dev build (`dotnet build` keeps its `.pdb` files and commit ID).
- Copy rules: plain wording, no slogans. Add a changelog line under "OpenScan development:".

## Review Focus

- **A future project or SDK update re-adds commit-dependent output.** The release should fail loudly before uploading, not silently ship 100+ files again. Task 1's guard is checked by running it against the old v1.0.1 stage folder.
- **The transition release removes `.pdb` files from existing installs.** The diff must list them as removed, and applying must delete them. The existing `ManifestDiff`/`UpdateApplier` tests already cover deletes. Task 1, Step 5 checks that the dry-run summary reports the removals.
- **Determinism across runs.** A second dry run, compared against the first run's manifest, must report 0 changed files (Task 1, Step 6).

---

### Task 1: Commit-independent release builds

**Files:**
- Modify: `tools/Release-OpenScan.ps1`
- Modify: `README.md` (Releasing section)
- Modify: `CHANGELOG.md`

**Interfaces:**
- Consumes: the existing script functions `Invoke-Checked`, `Invoke-Quiet` and `Get-Dotnet`, and the existing `-PreviousManifest` and `-DryRun` parameters.
- Produces: `function Assert-NoCommitInVersions([string] $folder)`. It throws `"<relative path> has commit-specific version '<ProductVersion>'; release builds must not include the commit ID."` for the first `.dll` or `.exe` under `$folder` whose `VersionInfo.ProductVersion` contains `+`.

- [ ] **Step 1: Prove the guard is needed.** Dot-source just the function in a scratch PowerShell session, or temporarily call it on its own, and run it against `.openscan-release\1.0.1\stage`.
  Expected: it throws on the first `NAPS2.*` assembly (version `9.0.1+4fec84f…`). If that folder is gone, run `.\tools\Release-OpenScan.ps1 -DryRun` on `master` first to recreate a stage folder with commit IDs.

- [ ] **Step 2: Add the properties to both `dotnet publish` calls.**
  - Define `$deterministic = @("-p:IncludeSourceRevisionInInformationalVersion=false", "-p:DebugType=None", "-p:DebugSymbols=false")` once.
  - Append it to the `NAPS2.App.Wpf` argument list (alongside `-p:OpenScanRelease=true`) and to the `OpenScan.Launcher` argument list.

- [ ] **Step 3: Call `Assert-NoCommitInVersions $stage`** after the launcher is copied in and before hashing. Use `Get-ChildItem -Recurse -File -Include *.dll,*.exe` and skip files whose `ProductVersion` is null or empty.

- [ ] **Step 4: Syntax-check the script.**
  Run: `$t=$null; $e=$null; [void][System.Management.Automation.Language.Parser]::ParseFile("$PWD\tools\Release-OpenScan.ps1",[ref]$t,[ref]$e); $e.Count`
  Expected: `0`

- [ ] **Step 5: Dry run against the live v1.0.1.** Bump `OpenScanVersion` locally to `1.0.2` without committing it, then run `.\tools\Release-OpenScan.ps1 -DryRun`.
  Expected:
  - The guard passes.
  - The summary shows about 354 total files, about 104 changed, and `9 removed` (the `.pdb` files).
  - The zip is about 4 MB.
  - `app\` contains no `*.pdb`.

  Then revert the version bump.

- [ ] **Step 6: Determinism check.** Run `.\tools\Release-OpenScan.ps1 -DryRun -PreviousManifest .openscan-release\1.0.1\openscan-manifest.json`, then copy that run's manifest out of `.openscan-release` to the scratchpad. Run the dry run again with `-PreviousManifest <copied path>`.
  Expected: `0 changed (0 added), 0 removed`.

- [ ] **Step 7: Docs.**
  - README Releasing section: replace "Builds are deterministic, so files whose source didn't change are not uploaded again." with "Release builds leave out the commit ID and debug symbols, so a file is uploaded again only when its code changes. The script stops if any file still carries a commit ID."
  - CHANGELOG: under "OpenScan development:", add "Release builds no longer change every file on each commit, so updates download only what changed."

- [ ] **Step 8: Commit and push.**

```bash
git add tools/Release-OpenScan.ps1 README.md CHANGELOG.md docs/superpowers/plans/2026-12-23-smaller-update-releases.md
git commit -m "Build commit-independent releases so updates ship only changed files"
git push origin feature/smaller-update-releases
```

### Task 2: Ship v1.0.2 and confirm the next update is small (owner approval required)

Publishing is outward-facing. Ask before Step 1.

- [ ] **Step 1:** After the merge to `master`, bump `OpenScanVersion` to `1.0.2` on the branch and run `.\tools\Release-OpenScan.ps1 -Notes "Smaller updates: future releases download only the files that changed."`.
  Expected: about 104 changed and 9 removed, a zip of about 4 MB, and the release published.
- [ ] **Step 2:** Update a 1.0.1 install with the scratchpad driver (`e2e-driver/drive.cs`), the same way as the v1.0.1 test. Then run the launcher's `--apply-update`.
  Expected: the version is 1.0.2 and no `*.pdb` remains under `app\`.
- [ ] **Step 3 (proof of gain, optional):** Next time real code changes, the dry-run summary should list only the touched projects' DLLs.
