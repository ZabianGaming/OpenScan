# OpenScan Update Checker Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Let OpenScan release installs check this repo's GitHub releases, download only changed files, and apply them with an app-only restart.

**Architecture:** A release is a full file manifest plus a zip of the files that changed in that release. The app (NAPS2.Lib, `NAPS2.Update.OpenScan` namespace) compares manifests, downloads and verifies the needed zips into `updates/staging`, and writes `updates/pending.txt`. On exit it starts the root launcher with `--apply-update <pid>`, and the launcher swaps the files with backup and rollback, then relaunches the app.

**Tech Stack:** C# / .NET 11 (NAPS2.Lib, Eto.Forms UI hosted in WPF), Newtonsoft.Json, HttpClient; launcher is net462 with no packages; xunit.v3 + NSubstitute + RichardSzalay.MockHttp; PowerShell + `gh` for releasing.

**Spec:** `docs/superpowers/specs/2026-12-23-update-checker-design.md`

## Global Constraints

- Repo: `ZabianGaming/OpenScan`. Latest-release endpoint: `https://api.github.com/repos/ZabianGaming/OpenScan/releases/latest`. The `OPENSCAN_UPDATE_REPO` env var (`owner/name`) overrides the repo, for testing only.
- HTTP `User-Agent: OpenScan-Updater` (generic; no user details in any request).
- Asset names: `openscan-manifest.json`, `openscan-files.zip`. Tags: `v<semver>`, first `v1.0.0`.
- Manifest paths are relative to the install root with `/` separators; `sha256` is lowercase hex; `rid` is `win-x64`.
- Install layout: `OpenScan.exe`, `.openscan-launch-target` (contents `app\NAPS2.exe`), `openscan-manifest.json`, `app/`, `updates/`.
- A release install is one where `openscan-manifest.json` exists in the install root (the parent of `AssemblyHelper.EntryFolder`). Anything else is a dev build: the launch check does nothing, and the Updates window shows `Development build — updates apply to release installs only.`
- Never offer the naps2.com update. Never install without a click. Any failure while applying restores the previous files and relaunches the old version.
- UI copy is hard-coded English (like the existing `"Fit"` label in `WpfDesktopForm`); no `UiStrings.resx` changes.
- Check on every launch when `CheckForUpdates` is true; for OpenScan, `CheckForUpdates` now defaults to `true`.
- Owner UI preferences: compact rows, clear labels, a brief description under controls, no ornamental badges or slogans.

## Review Focus

1. **Offline or GitHub down / rate-limited (HTTP 403) during the launch check:** nothing visible happens and the error is logged. In the window it shows `Couldn't check for updates. Check your internet connection and try again.` (Task 2 test `Check_HttpError_Throws`; Task 6 test `Initialize_CheckFails_NoNotification`.)
2. **The latest release has no `openscan-manifest.json` asset (half-published release):** treated as no update, not as an error. (Task 2 test `Check_ReleaseWithoutManifest_ReturnsNull`.)
3. **A file in `app/` is locked while applying (antivirus, a second OpenScan window):** the launcher retries for 10 s, then rolls everything back and relaunches the old version. (Task 4 test `Apply_LockedFile_RollsBack`.)
4. **The user cancels closing (unsaved pages dialog) after Update and restart:** nothing is applied, staging stays, and the next click re-stages. (Task 6 test `Cleanup_NotCalled_NoLaunch`, ensured by launching only from `Cleanup()`.)
5. **The downloaded zip is truncated or tampered with:** the hash mismatch aborts and deletes staging, and the install stays untouched. (Task 3 test `Stage_HashMismatchThrowsAndCleans`.)

---

## File Structure

- `NAPS2.Lib/Update/OpenScan/OpenScanManifest.cs`: manifest model, parse/serialize, `ManifestDiff`.
- `NAPS2.Lib/Update/OpenScan/GitHubReleaseClient.cs`: latest release + asset download over HttpClient.
- `NAPS2.Lib/Update/OpenScan/OpenScanUpdater.cs`: `IOpenScanUpdater`, check / stage / schedule apply.
- `NAPS2.Lib/Update/OpenScan/PendingUpdateFile.cs`: the `updates/pending.txt` format (compiled into both the app and the launcher).
- `OpenScan.Launcher/UpdateApplier.cs`: swap with backup/rollback (net462-compatible C#; also compiled into NAPS2.Lib.Tests).
- `OpenScan.Launcher/Program.cs`: `--apply-update` wiring, `.old` cleanup.
- `NAPS2.Lib/EtoForms/Ui/UpdatesForm.cs`: the Updates window.
- `NAPS2.Lib/EtoForms/Notifications/OpenScanUpdateNotification.cs` (+ view): opens the Updates window.
- `NAPS2.Setup/targets/OpenScanVersion.props`: `OpenScanVersion`.
- `tools/Release-OpenScan.ps1`: publish, diff and create the release.
- Tests: `NAPS2.Lib.Tests/Update/OpenScan/*Tests.cs`.

---

### Task 1: Manifest model and diff

**Files:**
- Create: `NAPS2.Lib/Update/OpenScan/OpenScanManifest.cs`
- Test: `NAPS2.Lib.Tests/Update/OpenScan/ManifestDiffTests.cs`

**Interfaces:**
- Produces:
  - `record ManifestFile(string Path, string Sha256, long Size, string Release)`
  - `record OpenScanManifest(string Version, string Rid, IReadOnlyList<ManifestFile> Files)` with `static OpenScanManifest Parse(string json)`, `string ToJson()`, `static OpenScanManifest Load(string path)`, `Version ParsedVersion` (strips a leading `v`).
  - `record UpdatePlan(IReadOnlyList<ManifestFile> Needed, IReadOnlyList<string> Removed, IReadOnlyList<string> ReleaseTags)`
  - `static class ManifestDiff { UpdatePlan Compute(OpenScanManifest installed, OpenScanManifest latest); }`. Path comparison is ordinal-ignore-case (Windows). `ReleaseTags` are distinct, in the order of first appearance in `Needed`.

- [ ] **Step 1: Write failing tests**: `Compute_ChangedHash_IsNeeded`, `Compute_NewPath_IsNeeded`, `Compute_SameHash_NotNeeded`, `Compute_MissingInLatest_IsRemoved`, `Compute_PathCaseDiffers_TreatedSame`, `Compute_TagsDistinct` (three needed files in releases `v1.1.0`, `v1.2.0`, `v1.1.0` → tags `["v1.1.0","v1.2.0"]`), `Parse_RoundTrips` (`Parse(m.ToJson())` equals `m` field-for-field), and `ParsedVersion_StripsV` (`"v1.3.0"` → `new Version(1,3,0)`).
- [ ] **Step 2: Run, expect failure.** `dotnet test --project NAPS2.Lib.Tests -- --filter-namespace NAPS2.Lib.Tests.Update.OpenScan`. Expected: build error (types missing).
- [ ] **Step 3: Implement** using Newtonsoft with camelCase property names matching the spec's JSON (`version`, `rid`, `files[].path/sha256/size/release`).
- [ ] **Step 4: Run tests.** Expected: all PASS.
- [ ] **Step 5: Commit**: `Add OpenScan update manifest and diff`.

### Task 2: GitHub release client and update check

**Files:**
- Create: `NAPS2.Lib/Update/OpenScan/GitHubReleaseClient.cs`, `NAPS2.Lib/Update/OpenScan/OpenScanUpdater.cs`
- Test: `NAPS2.Lib.Tests/Update/OpenScan/OpenScanUpdaterCheckTests.cs`

**Interfaces:**
- Consumes: Task 1 types.
- Produces:
  - `record ReleaseAsset(string Name, string DownloadUrl, long Size)`; `record GitHubRelease(string Tag, string Notes, IReadOnlyList<ReleaseAsset> Assets)`
  - `class GitHubReleaseClient(HttpClient http, string repo)`: `Task<GitHubRelease> GetLatest(CancellationToken ct)`, `Task<GitHubRelease> GetByTag(string tag, CancellationToken ct)`, `Task<string> GetString(string url, CancellationToken ct)`, `Task DownloadTo(string url, string path, IProgress<long>? bytes, CancellationToken ct)`. It sets the User-Agent; non-success status → `HttpRequestException`.
  - `record OpenScanUpdate(string Version, string Notes, OpenScanManifest Manifest, UpdatePlan Plan, IReadOnlyList<ReleaseAsset> Zips, long DownloadBytes)`
  - `interface IOpenScanUpdater { bool IsReleaseInstall { get; } string? InstalledVersion { get; } Task<OpenScanUpdate?> Check(CancellationToken ct); Task Stage(OpenScanUpdate update, IProgress<(long done, long total)>? progress, CancellationToken ct); void ScheduleApplyOnExit(); bool ApplyScheduled { get; } void LaunchScheduledApply(); }`
  - `class OpenScanUpdater(GitHubReleaseClient client, string installRoot) : IOpenScanUpdater`, plus a DI constructor that builds the client from `new HttpClient()` and repo `Environment.GetEnvironmentVariable("OPENSCAN_UPDATE_REPO") ?? "ZabianGaming/OpenScan"`, with `installRoot = Path.GetFullPath(Path.Combine(AssemblyHelper.EntryFolder, ".."))`.
- `Check` logic: latest tag ≤ installed → `null`; there's no `openscan-manifest.json` asset → `null`; otherwise diff. For each tag in `Plan.ReleaseTags`, use the latest release's own `openscan-files.zip` if the tag is the latest's, else `GetByTag(tag)`. `DownloadBytes` is the sum of those zip sizes. A dev build returns `null` without HTTP.

- [ ] **Step 1: Write failing tests** with `MockHttpMessageHandler` and a temp install root containing an installed manifest `v1.0.0`:
  - `Check_NewerRelease_ReturnsPlanAndSize`: latest `v1.2.0` needs files from `v1.1.0` and `v1.2.0` → `Zips.Count == 2`, `DownloadBytes == 300 + 500` (asset sizes in the mocked JSON).
  - `Check_SameVersion_ReturnsNull`
  - `Check_ReleaseWithoutManifest_ReturnsNull`
  - `Check_HttpError_Throws`: 403 → `HttpRequestException`.
  - `Check_DevBuild_ReturnsNullWithoutRequests`: no manifest in the root → `null`, and `mock.GetMatchCount` is 0.
  - `Requests_SendUserAgent`: the request has `User-Agent: OpenScan-Updater`.
- [ ] **Step 2: Run, expect failure.** Same command as Task 1.
- [ ] **Step 3: Implement** `GitHubReleaseClient` (parse `tag_name`, `body`, `assets[].name/browser_download_url/size`) and `OpenScanUpdater.Check`/`IsReleaseInstall`/`InstalledVersion`. Leave `Stage` and the apply members throwing `NotImplementedException` until Task 3.
- [ ] **Step 4: Run tests.** Expected: PASS.
- [ ] **Step 5: Commit**: `Check GitHub releases for OpenScan updates`.

### Task 3: Download, verify and stage

**Files:**
- Create: `NAPS2.Lib/Update/OpenScan/PendingUpdateFile.cs`
- Modify: `NAPS2.Lib/Update/OpenScan/OpenScanUpdater.cs`
- Test: `NAPS2.Lib.Tests/Update/OpenScan/OpenScanUpdaterStageTests.cs`

**Interfaces:**
- Consumes: Task 2 `OpenScanUpdate`, `GitHubReleaseClient.DownloadTo`.
- Produces:
  - `static class PendingUpdateFile { const string RelativePath = "updates/pending.txt"; void Write(string path, IEnumerable<string> replace, IEnumerable<string> delete); (List<string> Replace, List<string> Delete) Read(string path); }`. The format has one entry per line, `R\t<path>` or `D\t<path>`, UTF-8. It must compile on net462 (no Newtonsoft, no newer BCL APIs).
  - `Stage` downloads each zip to `updates/download/<tag>.zip` and extracts only `Plan.Needed` paths to `updates/staging/<path>`, checking each file's SHA-256 against the manifest. It then writes the latest manifest to `updates/staging/openscan-manifest.json` and writes `pending.txt` with `R` for every needed path plus `openscan-manifest.json`, and `D` for `Plan.Removed`. Progress reports cumulative downloaded bytes against `DownloadBytes`. Any exception or cancellation deletes `updates/download`, `updates/staging` and `pending.txt`, then rethrows. Delete any leftover staging before starting.

- [ ] **Step 1: Write failing tests** (MockHttp serves in-memory zips):
  - `Stage_WritesStagedFilesAndPending`: the staged bytes equal the zip entries; `pending.txt` lists `R app/NAPS2.Lib.dll`, `R openscan-manifest.json`, `D app/Old.dll`.
  - `Stage_OnlyExtractsNeededEntries`: a zip entry not in `Needed` isn't staged.
  - `Stage_HashMismatchThrowsAndCleans`: throws `InvalidDataException`; no `updates/staging` and no `pending.txt` afterward.
  - `Stage_MissingEntryThrows`: a needed path is absent from its zip → `InvalidDataException`.
  - `Stage_Cancelled_Cleans`.
  - `PendingUpdateFile_RoundTrips`.
- [ ] **Step 2: Run, expect failure.**
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run tests.** Expected: PASS.
- [ ] **Step 5: Commit**: `Stage verified OpenScan update files`.

### Task 4: Launcher applies updates with rollback

**Files:**
- Create: `OpenScan.Launcher/UpdateApplier.cs`
- Modify: `OpenScan.Launcher/Program.cs`, `OpenScan.Launcher/OpenScan.Launcher.csproj` (compile-link `..\NAPS2.Lib\Update\OpenScan\PendingUpdateFile.cs`), `NAPS2.Lib.Tests/NAPS2.Lib.Tests.csproj` (compile-link `..\OpenScan.Launcher\UpdateApplier.cs`)
- Test: `NAPS2.Lib.Tests/Update/OpenScan/UpdateApplierTests.cs`

**Interfaces:**
- Consumes: `PendingUpdateFile`.
- Produces:
  - `public static class UpdateApplier` in namespace `OpenScan.Launcher`: `enum ApplyResult { NoPendingUpdate, Applied, RolledBack }`; `ApplyResult Apply(string root, TimeSpan lockRetry)`; `void CleanupOld(string root)`.
  - `Apply` reads `pending.txt`. For each `R` path it moves the current file (if any) to `updates/backup/<path>`, then moves `updates/staging/<path>` into place. For each `D` path it moves the file to backup. Each move retries `IOException`/`UnauthorizedAccessException` until `lockRetry` elapses. The root `OpenScan.exe` is handled by renaming the current file to `OpenScan.exe.old` instead of backing it up. On success it deletes backup, staging, download and `pending.txt` and returns `Applied`. On failure it moves every backed-up file back (restores `OpenScan.exe.old` too), deletes staging and `pending.txt`, and returns `RolledBack`.
  - `Program.Main` with `--apply-update <pid>`: wait for the pid to exit (30 s max, ignore if already gone), then `Apply(root, TimeSpan.FromSeconds(10))`, then launch the target as normal. On `RolledBack`, show `Update failed. OpenScan was restored to the previous version.` (MessageBox, "OpenScan"). Every normal start calls `CleanupOld(root)` first.

- [ ] **Step 1: Write failing tests** against temp folders:
  - `Apply_ReplacesAndDeletes`: the files have new contents, the deleted file is gone, and backup/staging/pending are removed.
  - `Apply_AddsNewFileInNewFolder`
  - `Apply_LockedFile_RollsBack`: hold a `FileStream` with `FileShare.None` on one target and use `lockRetry: 200ms` → `RolledBack`; every original file is byte-identical and the deleted file is restored.
  - `Apply_ReplacesRunningLauncher`: `OpenScan.exe` becomes the new bytes, and `OpenScan.exe.old` holds the old ones. `CleanupOld` deletes it.
  - `Apply_NoPending_ReturnsNoPendingUpdate`
- [ ] **Step 2: Run, expect failure.**
- [ ] **Step 3: Implement `UpdateApplier` and wire `Program.Main`.** Keep `GetRawArguments()` passthrough for normal launches.
- [ ] **Step 4: Run tests, then build the launcher.** Run the tests, then `dotnet build OpenScan.Launcher`. Expected: tests PASS and the build has 0 errors.
- [ ] **Step 5: Commit**: `Apply staged updates from the OpenScan launcher`.

### Task 5: Updates window and Tools menu entry

**Files:**
- Create: `NAPS2.Lib/EtoForms/Ui/UpdatesForm.cs`
- Modify: `NAPS2.Lib/EtoForms/Ui/DesktopCommands.cs` (add `ActionCommand CheckForUpdates`, text `Check for updates`), `NAPS2.Lib/EtoForms/Desktop/DesktopSubFormController.cs` (`public void ShowUpdatesForm() => _formFactory.Create<UpdatesForm>().ShowModal();`), `NAPS2.Lib.Wpf/EtoForms/Ui/WpfDesktopForm.cs` (`ShowScanTools`: `.Append(Commands.CheckForUpdates)` between `Settings` and `About`)

**Interfaces:**
- Consumes: `IOpenScanUpdater`, `Naps2Config`, `DesktopFormProvider` (to close the desktop form).
- Produces: `class UpdatesForm : EtoDialogBase` (constructor `(Naps2Config config, IOpenScanUpdater updater, DesktopFormProvider desktopFormProvider)`). Its layout uses the existing `L.Column/L.Row` helpers and has these rows:
  1. `Installed version` value, and `Latest version` value (or `Checking…` / `Up to date`).
  2. Release notes: read-only multi-line text, about 8 lines high, shown only when an update exists.
  3. A status line plus a progress bar shown only while downloading.
  4. Buttons: `Check now`, `Update and restart` (disabled unless an update exists; when it does, the label reads `Update and restart (4.2 MB)` using MB to one decimal place), `Cancel download` while downloading, and `Close`.
  5. Checkbox `Check for updates on launch` with the description `OpenScan checks GitHub quietly each time it starts and shows a notice when an update is ready.` It is bound to `config.User` `CheckForUpdates`.
- Behavior: it checks automatically when opened. A dev build disables `Check now` and `Update and restart` and shows the dev-build line from Global Constraints. A check failure shows `Couldn't check for updates. Check your internet connection and try again.` Update and restart runs `Stage` with progress, then `ScheduleApplyOnExit()`, closes this dialog and calls `desktopFormProvider.DesktopForm.Close()`. A staging failure shows `The update couldn't be downloaded. Nothing was changed.`

- [ ] **Step 1: Implement.** It's UI glue with no unit tests; the logic is covered in Tasks 2, 3 and 6.
- [ ] **Step 2: Build the app.** `dotnet build NAPS2.App.Wpf -r win-x64`. Expected: 0 errors.
- [ ] **Step 3: Visual check.** Run the dev build (`OpenScan.exe`), then open Tools → Check for updates. Expected: the dev-build line shows, the toggle persists across reopen, and the layout is compact in both light and dark themes.
- [ ] **Step 4: Commit**: `Add the Updates window and Tools menu entry`.

### Task 6: App wiring: DI, launch check, notification, apply on exit

**Files:**
- Create: `NAPS2.Lib/EtoForms/Notifications/OpenScanUpdateNotification.cs` (model + `OpenScanUpdateNotificationView : LinkNotificationView`)
- Modify: `NAPS2.Lib/Modules/GuiModule.cs` (register `OpenScanUpdater` as `IOpenScanUpdater`, single instance), `NAPS2.Lib/EtoForms/Desktop/DesktopController.cs`, `NAPS2.Lib/EtoForms/Notifications/INotify.cs`, `Notify.cs`, `StubNotify.cs`, `NAPS2.Lib/Config/InternalDefaults.cs` (`CheckForUpdates = true`), `NAPS2.Lib/EtoForms/Ui/AboutForm.cs` (remove `UpdateCheckWidget` and its `IUpdateChecker` dependency), `NAPS2.Lib/TestScenarios/TestScenarioModule.cs` if registration conflicts
- Test: `NAPS2.Lib.Tests/WinForms/DesktopControllerTests.cs`

**Interfaces:**
- Consumes: `IOpenScanUpdater` (Tasks 2/3), `ShowUpdatesForm` (Task 5).
- Produces:
  - `INotify.OpenScanUpdateAvailable(OpenScanUpdate update, Action openUpdates)`. The view shows title `Update available` and link `Version {update.Version} — view update`. Clicking runs `openUpdates` and hides.
  - `DesktopController` takes `IOpenScanUpdater` in place of `IUpdateChecker`. `ShowUpdatePrompt()` becomes: if `CheckForUpdates && !NoUpdatePrompt && updater.IsReleaseInstall`, call `Check` on a background task. On a result, call `_notify.OpenScanUpdateAvailable(update, () => _desktopSubFormController.ShowUpdatesForm())`. On fault, log `Error checking for updates`. Always set `HasCheckedForUpdates`/`LastUpdateCheckDate` on success. There's no 7-day interval.
  - `Cleanup()` ends with `if (_openScanUpdater.ApplyScheduled) _openScanUpdater.LaunchScheduledApply();`. `LaunchScheduledApply` starts `<root>/OpenScan.exe --apply-update <current pid>` with `UseShellExecute = false`. `ScheduleApplyOnExit()` sets the flag and `DesktopController.SkipRecoveryCleanup` is left untouched, so the normal unsaved-pages prompt still runs.
  - Uses `DesktopSubFormController.ShowUpdatesForm()` from Task 5. Implements `OpenScanUpdater.ScheduleApplyOnExit`, `ApplyScheduled` and `LaunchScheduledApply`.

- [ ] **Step 1: Rewrite the update tests** in `DesktopControllerTests` to substitute `IOpenScanUpdater` (`IsReleaseInstall` returns true):
  - `Initialize_WithUpdateChecksDisabled_DoesntCheck`
  - `Initialize_WithNoUpdate_DoesntNotify`
  - `Initialize_WithUpdate_Notifies`
  - `Initialize_WithNoUpdatePrompt_DoesntCheck`
  - `Initialize_RecentCheck_StillChecks`: a check 1 day ago still checks, replacing the old 7-day tests.
  - `Initialize_DevBuild_DoesntCheck`
  - `Initialize_CheckFails_NoNotification`
  - `Cleanup_WithScheduledApply_LaunchesApply`
  - `Cleanup_NotCalled_NoLaunch`: `ScheduleApplyOnExit` without `Cleanup` → `LaunchScheduledApply` received 0 times.
- [ ] **Step 2: Run, expect failure.** `dotnet test --project NAPS2.Lib.Tests -- --filter-class NAPS2.Lib.Tests.WinForms.DesktopControllerTests`.
- [ ] **Step 3: Implement the wiring above.** Keep the old `UpdateChecker`/`UpdateCheckWidget` classes and their own tests (unused by OpenScan, untouched).
- [ ] **Step 4: Run the full Lib tests.** `dotnet test --project NAPS2.Lib.Tests`. Expected: PASS (no new failures relative to `master`; note any pre-existing ones).
- [ ] **Step 5: Commit**: `Check for OpenScan updates on launch`.

### Task 7: Versioning, release script, docs

**Files:**
- Create: `NAPS2.Setup/targets/OpenScanVersion.props` (`<OpenScanVersion>1.0.0</OpenScanVersion>`), `tools/Release-OpenScan.ps1`
- Modify: `README.md` (an "Install" section explaining that new users download the `v1.0.0` assets `openscan-files.zip` + `openscan-manifest.json`, unzip both into one folder, run `OpenScan.exe` and update in-app; plus a "Releasing" section), `CHANGELOG.md`

**Interfaces:**
- Script: `tools/Release-OpenScan.ps1 -Notes <string> [-DryRun]`.
  1. Read the version from `OpenScanVersion.props`. Fail if the tag `v<version>` already exists.
  2. Run `dotnet publish NAPS2.App.Wpf -c Release -r win-x64 -p:PublishSingleFile=false -o <stage>\app` and `dotnet publish OpenScan.Launcher -c Release -o <launcherOut>`. Copy `OpenScan.exe` to `<stage>` and write `<stage>\.openscan-launch-target` = `app\NAPS2.exe`.
  3. `gh release download --pattern openscan-manifest.json` from the latest release (none is OK, so this becomes the first release).
  4. Hash every file under `<stage>` except the manifest itself. Keep the previous `release` when path and hash match, else use `v<version>`. Write `<stage>\openscan-manifest.json`.
  5. Zip the changed files (including the root `.openscan-launch-target` and `OpenScan.exe` when changed) to `openscan-files.zip`.
  6. Print the counts of changed/added/removed files and the zip size. Unless `-DryRun`, run `gh release create v<version> openscan-files.zip openscan-manifest.json --title "OpenScan <version>" --notes <Notes>`.
- The first release's zip also contains `openscan-manifest.json` so unzipping gives a complete install; later zips don't need it (the updater writes it).

- [ ] **Step 1: Write the script and props file.**
- [ ] **Step 2: Determinism check.** Run `-DryRun` twice with no code changes in between and save each manifest. Expected: the second run reports 0 changed files against the first manifest (point it at the saved first manifest with a `-PreviousManifest <path>` parameter, which the script also supports). If some files differ every build, list them in the README's Releasing section as known always-uploaded files.
- [ ] **Step 3: Update the README and CHANGELOG** ("Added Check for updates with automatic checks on launch; releases ship only changed files.").
- [ ] **Step 4: Commit**: `Add OpenScan versioning and release script`.

### Task 8: End-to-end update (needs owner OK before publishing)

Creating GitHub releases is outward-facing. Ask the owner first and offer a throwaway test repo (`OPENSCAN_UPDATE_REPO`) as the alternative.

- [ ] **Step 1: Publish v1.0.0.** With approval, set the version to `1.0.0`, run the script, unzip the release into a fresh folder and run it. Expected: Tools → Check for updates says `Up to date`.
- [ ] **Step 2: Publish v1.0.1.** Make a visible change (e.g. the About title), bump the version to `1.0.1` and release. Expected: the script reports only a few changed files.
- [ ] **Step 3: Update the install.** Relaunch the 1.0.0 install. Expected: the notification appears, the window shows the size, and Update and restart reopens 1.0.1 within seconds with the installed manifest at `1.0.1`.
- [ ] **Step 4: Test rollback.** Lock a file in `app/` (open it with `FileShare.None` from PowerShell), then update. Expected: the failure message appears and 1.0.0 still runs.
- [ ] **Step 5: Push and report.** Push the branch and report the results. The branch isn't merged to `master` without the owner's request.
