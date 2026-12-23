# OpenScan update checker — design

## Intent

OpenScan is used by the owner, their mom, and a few local people. None of them
should have to build from source or re-download the whole app to get a fix.
They should open OpenScan, be told an update exists, click once, and be on the
new version a few seconds later. Releases on GitHub should hold only what
changed, so releases stay small and updates download quickly.

## Goals

- **Tools → Check for updates** in the scan pane's Tools menu (beside Settings
  and About) opens a small Updates window showing:
  - installed version and latest version
  - the latest release's notes
  - the download size for this machine ("Update to 1.3.0 — 4.2 MB")
  - **Update and restart** button (disabled when up to date)
  - **Check for updates on launch** toggle, on by default, persisted in user config
- With the toggle on, OpenScan checks once in the background shortly after every
  launch. If an update exists it shows the existing bottom-right update
  notification (`UpdateNotificationView`), whose action opens the Updates window.
  No modal pop-ups; failures are logged silently.
- Updating restarts the app only (never the computer): OpenScan closes, files are
  swapped, OpenScan reopens.
- Each GitHub release uploads only files that are new or changed since the
  previous release.
- Users who skipped versions (1.0 → 1.3) download only the release archives that
  contain files they are missing.

## Non-goals

- Source-folder updating / rebuilding on the user's machine (considered, rejected — see Approaches).
- ARM64 builds (win-x64 only for now; the manifest carries an `rid` so arm64 can be added later).
- Code signing / custom signature keys. Integrity comes from SHA-256 hashes in a
  manifest fetched over HTTPS from GitHub. Acceptable for this audience.
- An installer (MSI/EXE). The app stays a portable folder.
- Linux/Mac.

## Anti-goals

- Never leave a user with a broken install. Any failure during apply restores the previous files and relaunches the old version.
- Never silently install. Downloading/applying only happens after the user clicks.
- Never offer the upstream NAPS2 update (naps2.com) in OpenScan.

## Approaches

| | Source folder + source patches | **Ready-to-run folder + changed-file patches (chosen)** | Single-file exe, full download |
|---|---|---|---|
| User needs | .NET 11 SDK | nothing | nothing |
| Typical update | KB, then 1–3 min rebuild, can fail | a few MB, seconds | ~80 MB every time |
| Fit | developers only | everyone | defeats "only changed files" |

The owner picked the ready-to-run folder: users are non-developers, and the
restart is app-only. Source remains available via GitHub's automatic source zip
on every release.

## Install layout (portable folder)

```
OpenScan/
  OpenScan.exe              root launcher (net462); also applies staged updates
  .openscan-launch-target   "app\NAPS2.exe"
  openscan-manifest.json    copy of the manifest this install was built from = installed version + file hashes
  app/                      published WPF app, multi-file (not single-file), ~329 files
  updates/                  staging/backup area (created on demand)
```

The root launcher and `.openscan-launch-target` already exist for dev builds; a
release reuses them with the target pointed at `app\NAPS2.exe`.

A dev build (no `openscan-manifest.json` next to the launcher) shows "Development
build — updates apply to release installs only" in the Updates window, and the
launch check does nothing.

## Versioning

- OpenScan has its own semantic version (`1.0.0` first), independent of NAPS2's
  `9.0b1`. Single source of truth: an `OpenScanVersion` MSBuild property in one
  props file, written into the manifest by the release script.
- Release tags: `v1.0.0`, `v1.1.0`, … The installed version is read from the
  installed `openscan-manifest.json`, not from assembly versions.

## Release format

Each GitHub release `vX.Y.Z` has these assets:

- `openscan-manifest.json`
  ```json
  {
    "version": "1.3.0",
    "rid": "win-x64",
    "files": [
      { "path": "app/NAPS2.Lib.dll", "sha256": "…", "size": 1234567, "release": "v1.3.0" },
      { "path": "app/coreclr.dll",   "sha256": "…", "size": 4946728, "release": "v1.0.0" },
      { "path": "OpenScan.exe",      "sha256": "…", "size": 12345,   "release": "v1.1.0" }
    ]
  }
  ```
  `files` is the complete file list of that version. `release` names the release
  whose `openscan-files.zip` holds that exact file.
- `openscan-files.zip` — only the files whose `release` equals this tag (new or
  changed), stored at their relative paths. For `v1.0.0` this is everything, so the
  first release doubles as the full download for new users.
- Release notes = the GitHub release body (shown in the Updates window).

New users download `v1.0.0`'s `openscan-files.zip` and the manifest (README
explains), unzip, run `OpenScan.exe`, and update in-app to latest. *(Builder's
call whether to also attach a convenience full zip on occasional "baseline" releases.)*

### Release script

A repo script (`tools/Release-OpenScan.ps1`, using `dotnet` and `gh`):

1. `dotnet publish NAPS2.App.Wpf -c Release -r win-x64` with single-file disabled
   (override `PublishSingleFile=false`; keep self-contained and trimming), plus the
   launcher. Assemble the install layout in a staging folder.
2. Download the previous release's `openscan-manifest.json` (none for the first).
3. Hash every file. A file keeps the previous `release` tag if its path and hash
   match the previous manifest; otherwise it gets the new tag and goes in the zip.
4. Write the manifest, zip changed files, `gh release create vX.Y.Z` with both
   assets and notes (from a `--notes` argument or the CHANGELOG section).
5. Print a summary: files changed/added/removed, zip size.

Release builds must be deterministic so unchanged files hash identically. The SDK
default `Deterministic=true` should cover it; if some files (e.g. ReadyToRun
output) still differ every build, they just get uploaded each time. That costs
size but doesn't break anything. Verify on two consecutive builds.

## Client: checking

- `GET https://api.github.com/repos/ZabianGaming/OpenScan/releases/latest`
  (unauthenticated, public repo; send a generic `User-Agent: OpenScan-Updater`).
- Compare its tag to the installed version; if newer, fetch its `openscan-manifest.json` asset.
- Diff against the installed manifest by path + sha256:
  - **needed** = files in latest whose hash differs or are missing locally
  - **removed** = paths in installed manifest not in latest
  - **zips to fetch** = distinct `release` tags of needed files
  - **download size** = sum of those zips' asset sizes (from the releases API)
- Replace NAPS2's `UpdateChecker` registration with an `OpenScanUpdateChecker`
  implementing the same `IUpdateChecker` so existing notification plumbing is reused.
  Remove the naps2.com endpoint and NAPS2 signature check from the OpenScan path.
- The launch check happens on every launch (not NAPS2's 7-day interval), gated by
  the toggle. Reuse `CheckForUpdates` config as the toggle, default true for OpenScan.

## Client: downloading and applying

1. **Update and restart** downloads each needed zip to `updates/download/`, with
   progress via the existing operation progress UI and cancel support. Extract only
   needed files to `updates/staging/`, verifying each file's sha256 against the
   latest manifest. Any mismatch aborts with an error and deletes the staging folder.
2. Write `updates/pending.json` (staged files, removed paths, new manifest) and
   launch `OpenScan.exe --apply-update <pid>`, then close OpenScan normally
   (skipping recovery cleanup like NAPS2's updater does).
3. The launcher waits for that pid to exit (timeout ~30 s), then for each file
   moves the current file to `updates/backup/`, moves the staged file in, deletes
   removed paths (backing them up too), then writes the new `openscan-manifest.json`.
4. On any failure: restore everything from backup and launch the old version,
   showing "Update failed; OpenScan was restored to X.Y.Z."
5. On success: delete backup/staging, launch the new `app\NAPS2.exe`.
6. Launcher self-update: if `OpenScan.exe` itself changed, rename the running exe to
   `OpenScan.exe.old` (allowed on Windows), move the new one in, and delete
   `.old` on next start.
7. Open documents/pages: closing goes through the normal close path, so the
   existing unsaved-changes / recovery behavior applies. If the user cancels close,
   the update is cancelled and `pending.json` removed.

## Testing

- Unit tests (NAPS2.Lib.Tests): manifest diff (needed/removed/zips/size), version
  comparison, release-API parsing, dev-build detection.
- Unit tests for launcher apply logic against temp folders: success, hash
  mismatch, locked file → rollback, removed files, launcher self-replace.
- Manual end-to-end: publish v1.0.0 and v1.0.1 to a test fork or draft
  releases, install v1.0.0, update via UI.

## Left to the builder

- Exact Updates window layout (follow the existing WPF dialogs and the owner's UI preferences: compact, clear labels, no ornaments).
- Where the `OpenScanVersion` props file lives.
- Release script argument shape.
- Whether release creation is also wired into GitHub Actions later (not required now).
